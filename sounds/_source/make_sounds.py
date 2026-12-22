#!/usr/bin/env python3
"""Makes all built-in sounds and character effect sounds in sounds/.

Every sound is worked out from numbers here (additive synthesis, filtered noise and small
comb-filter tails): nothing is recorded, sampled or taken from anywhere else. Run it again
after changing a sound:

    python3 sounds/_source/make_sounds.py            # writes into sounds/
    python3 sounds/_source/make_sounds.py <folder>   # or into a folder of your choosing

The same numbers always give the same files, byte for byte. Needs Python 3 and numpy.

Reminder sounds (listed in SoundLibrary.BuiltIn):
  chime       three warm bell notes going up (C5, E5, G5)
  alarm       two groups of four soft, rounded alarm beeps
  eating      four crisp crunchy bites with gentle body thump, then a playful gulp
  sleeping    the opening six notes of Brahms' lullaby (Wiegenlied, 1868, public domain)
              on a cozy music box

Effect sounds (loaded via SoundLibrary.EffectBytes, not in BuiltIn):
  icy_breeze    airy swept wind gust with crystalline high sparkle tones (~1.40 s)
  wall_bonk     soft cushioned playful thud with brief puff and gentle tinkle (~0.30 s)
  thunderbolt   static charge ticks into crisp electric snap and crackling tail (~1.00 s)
  surf_swell    rising ocean whoosh, bubbly crest pops and soft surf decay (~1.80 s)
  water_splash  playful splash burst with a cute rising water bloop (~0.42 s)
  body_slam     heavy resonant floor thump, warm sub-boom and dust puff (~0.62 s)

To add a future effect sound (e.g. surf_swell, water_splash, thunderbolt), write a
generator returning (track, target_active_aw_db) and register it in EFFECT_SOUNDS.
"""
import os
import struct
import sys

import numpy as np

RATE = 44100
PEAK_CEILING_DB = -1.0
PEAK_CEILING = 10.0 ** (PEAK_CEILING_DB / 20.0)  # ~0.89125
REMINDER_TARGET_AW_DB = -15.5


def seconds(length):
    return np.arange(int(round(length * RATE))) / RATE


def place(track, sound, at):
    """Adds a sound into a track, starting `at` seconds in."""
    start = int(round(at * RATE))
    end = min(len(track), start + len(sound))
    if end > start:
        track[start:end] += sound[: end - start]


def cosine_fade(sound, attack, release):
    """Applies raised-cosine fade-in and fade-out ramps so envelopes start and end smoothly."""
    out = sound.copy()
    a = min(len(out), int(round(attack * RATE)))
    r = min(len(out), int(round(release * RATE)))
    if a > 0:
        out[:a] *= 0.5 * (1.0 - np.cos(np.pi * np.linspace(0.0, 1.0, a)))
    if r > 0:
        out[-r:] *= 0.5 * (1.0 + np.cos(np.pi * np.linspace(0.0, 1.0, r)))
    return out


def band(noise, low, high, order=4):
    """Smooth Butterworth-like FFT bandpass keeping frequencies between `low` and `high` Hz."""
    spectrum = np.fft.rfft(noise)
    freqs = np.fft.rfftfreq(len(noise), 1.0 / RATE)
    safe = np.maximum(freqs, 1.0)
    hp = 1.0 / (1.0 + (low / safe) ** (2 * order))
    lp = 1.0 / (1.0 + (safe / high) ** (2 * order))
    return np.fft.irfft(spectrum * hp * lp, len(noise))


def lowpass(signal, cutoff, order=4):
    """Smooth FFT low-pass filter."""
    spectrum = np.fft.rfft(signal)
    freqs = np.fft.rfftfreq(len(signal), 1.0 / RATE)
    lp = 1.0 / (1.0 + (np.maximum(freqs, 0.0) / cutoff) ** (2 * order))
    return np.fft.irfft(spectrum * lp, len(signal))


def comb_tail(signal, delays_ms=(23.0, 31.7, 41.3), gains=(0.24, 0.19, 0.14), damp=0.6):
    """Lightweight parallel feedback-free tap + damped echo tail for cozy warmth."""
    out = signal.copy()
    n = len(out)
    # Build two short reflection passes per delay line without needing scipy.
    for delay_ms, gain in zip(delays_ms, gains):
        d = int(round(delay_ms * 0.001 * RATE))
        if d <= 0 or d >= n:
            continue
        tap = np.zeros(n)
        tap[d:] = signal[: n - d] * gain
        tap2 = np.zeros(n)
        d2 = 2 * d
        if d2 < n:
            tap2[d2:] = signal[: n - d2] * (gain * gain * 1.4)
        reflected = tap + tap2
        reflected = lowpass(reflected, 3600.0, order=2) * damp + reflected * (1.0 - damp)
        out += reflected
    return out


def a_weighting_curve(freqs):
    """Standard IEC 61672 A-weighting linear amplitude response."""
    f = np.maximum(freqs, 1e-3)
    f2 = f * f
    num = (12194.0 ** 2) * (f2 * f2)
    den = (
        (f2 + 20.6 ** 2)
        * np.sqrt((f2 + 107.7 ** 2) * (f2 + 737.9 ** 2))
        * (f2 + 12194.0 ** 2)
    )
    ra = num / den
    # Normalize gain to 1.0 at 1 kHz (0 dB reference: -2.0 dB offset in standard formula).
    f1k = 1000.0
    f1k2 = f1k * f1k
    ra_1k = ((12194.0 ** 2) * (f1k2 * f1k2)) / (
        (f1k2 + 20.6 ** 2)
        * np.sqrt((f1k2 + 107.7 ** 2) * (f1k2 + 737.9 ** 2))
        * (f1k2 + 12194.0 ** 2)
    )
    return ra / ra_1k


def a_weighted_active_rms_db(signal):
    """Perceived loudness approximation: A-weighted RMS over active 20 ms blocks."""
    spec = np.fft.rfft(signal)
    freqs = np.fft.rfftfreq(len(signal), 1.0 / RATE)
    weighted = np.fft.irfft(spec * a_weighting_curve(freqs), len(signal))
    win = max(1, int(0.020 * RATE))
    n_blocks = len(weighted) // win
    if n_blocks < 1:
        rms = np.sqrt(np.mean(weighted * weighted))
        return 20.0 * np.log10(max(rms, 1e-12))
    blocks = weighted[: n_blocks * win].reshape(n_blocks, win)
    energies = np.mean(blocks * blocks, axis=1)
    peak_e = np.max(energies)
    if peak_e <= 1e-18:
        return -120.0
    # Ignore quiet silence tails (> 30 dB below loudest block) when balancing loudness.
    active = energies[energies >= peak_e * 0.001]
    mean_e = np.mean(active) if len(active) > 0 else peak_e
    return 20.0 * np.log10(max(np.sqrt(mean_e), 1e-12))


def soft_limit(signal, ceiling=PEAK_CEILING):
    """Smoothly compresses peaks only above 85% of ceiling so dynamics stay natural."""
    knee = ceiling * 0.85
    mag = np.abs(signal)
    if np.max(mag) <= ceiling:
        return signal
    out = signal.copy()
    over = mag > knee
    excess = (mag[over] - knee) / max(ceiling - knee, 1e-9)
    compressed = knee + (ceiling - knee) * np.tanh(excess)
    out[over] = np.sign(signal[over]) * compressed
    peak = np.max(np.abs(out))
    if peak > ceiling:
        out *= ceiling / peak
    return out


def warm_chime_note(pitch, length, ring=0.42, brightness=1.0, mallet_rng=None):
    """A soft, shimmering chime tone with detuned chorus pairs and subtle felt-mallet attack."""
    t = seconds(length)
    out = np.zeros_like(t)
    # Slightly detuned fundamental & octave add gentle warmth without stereo widening.
    partials = (
        (0.9978, 0.38),
        (1.0000, 0.72),
        (1.0024, 0.34),
        (2.0000, 0.34 * brightness),
        (2.0040, 0.14 * brightness),
        (2.9960, 0.13 * brightness),
        (4.1200, 0.045 * brightness),
    )
    for ratio, level in partials:
        decay = ring / (ratio ** 0.68)
        out += level * np.sin(2.0 * np.pi * pitch * ratio * t) * np.exp(-t / decay)
    if mallet_rng is not None:
        # Very short, soft felt-mallet thud so the note speaks organically.
        click_len = int(0.012 * RATE)
        mt = np.arange(click_len) / RATE
        burst = mallet_rng.standard_normal(click_len) * np.exp(-mt / 0.0032)
        burst = band(burst, max(300.0, pitch * 0.8), min(4200.0, pitch * 5.0), order=2)
        out[:click_len] += 0.10 * burst / (np.max(np.abs(burst)) + 1e-9)
    return cosine_fade(out, 0.0035, 0.045)


def music_box_tine(pitch, length, ring=0.50, accent=1.0, rng=None):
    """Delicate music-box tine pluck with metallic transient and gentle inharmonic shimmer."""
    t = seconds(length)
    out = np.zeros_like(t)
    partials = (
        (1.000, 1.00),
        (1.998, 0.28),
        (2.003, 0.20),
        (3.012, 0.11),
        (5.420, 0.045),
        (7.100, 0.018),
    )
    for ratio, level in partials:
        decay = ring / (ratio ** 0.82)
        out += level * np.sin(2.0 * np.pi * pitch * ratio * t) * np.exp(-t / decay)
    if rng is not None:
        plen = int(0.009 * RATE)
        pt = np.arange(plen) / RATE
        pluck = rng.standard_normal(plen) * np.exp(-pt / 0.0018)
        pluck = band(pluck, 1800.0, 6800.0, order=2)
        out[:plen] += 0.075 * pluck / (np.max(np.abs(pluck)) + 1e-9)
    return cosine_fade(out * accent, 0.0018, 0.040)


# ---- Reminder sounds (SoundLibrary.BuiltIn) ----


def chime():
    rng = np.random.default_rng(101)
    track = np.zeros(int(round(1.50 * RATE)))
    notes = ((523.25, 0.00, 0.88, 0.86), (659.25, 0.16, 0.96, 0.98), (783.99, 0.32, 1.08, 1.12))
    for pitch, at, velocity, bright in notes:
        place(track, warm_chime_note(pitch, 1.12, ring=0.44, brightness=bright, mallet_rng=rng) * velocity, at)
    track = comb_tail(track, delays_ms=(29.0, 43.0, 61.0), gains=(0.18, 0.14, 0.10), damp=0.65)
    return track, REMINDER_TARGET_AW_DB


def alarm():
    track = np.zeros(int(round(1.62 * RATE)))
    length = 0.090
    t = seconds(length)
    # Warm D6 bell/soft-square hybrid instead of piercing 1975 Hz + 3x harmonic.
    base_f = 1174.66
    contour = base_f * (1.0 + 0.014 * np.sin(np.pi * t / length))
    phase = 2.0 * np.pi * np.cumsum(contour) / RATE
    beep = (
        0.78 * np.sin(phase)
        + 0.18 * np.sin(2.0 * phase) * np.exp(-t / 0.085)
        + 0.07 * np.sin(3.0 * phase) * np.exp(-t / 0.055)
        + 0.14 * np.sin(0.5 * phase)
    )
    # Gentle soft-bell onset envelope so the beep has a natural crest above 0.3 linear peak.
    beep *= 0.78 + 0.35 * np.exp(-t / 0.022)
    beep = lowpass(beep, 3400.0, order=3)
    beep = cosine_fade(beep, 0.006, 0.014)
    for group in range(2):
        group_gain = 0.94 if group == 0 else 1.00
        for index in range(4):
            note_gain = group_gain * (0.94 + 0.025 * index)
            place(track, beep * note_gain, 0.03 + group * 0.80 + index * 0.15)
    track = comb_tail(track, delays_ms=(19.0, 31.0), gains=(0.10, 0.07), damp=0.72)
    return track, REMINDER_TARGET_AW_DB


def eating():
    rng = np.random.default_rng(7)
    track = np.zeros(int(round(1.50 * RATE)))
    bite_centers = ((920.0, 4800.0), (1180.0, 5600.0), (860.0, 4500.0), (1240.0, 5900.0))
    jitter_offsets = (0.000, 0.012, -0.008, 0.014)
    for bite in range(4):
        length = 0.16
        crunch = np.zeros(int(round(length * RATE)))
        for crack in range(11):
            at = rng.uniform(0.0, 0.105) if crack else 0.0
            size = rng.uniform(0.0032, 0.0115)
            ct = seconds(size * 4.5)
            grain = rng.standard_normal(len(ct)) * np.exp(-ct / size) * rng.uniform(0.42, 1.0)
            place(crunch, grain, at)
        lo, hi = bite_centers[bite]
        crisp = band(crunch, lo, hi, order=3)
        body = band(crunch, 160.0, 440.0, order=2)
        bt = seconds(length)
        combined = (crisp * 1.0 + body * 0.42) * np.exp(-bt / 0.082)
        place(track, cosine_fade(combined, 0.0018, 0.022), 0.035 + bite * 0.235 + jitter_offsets[bite])

    # Playful rounded gulp with warm harmonic touch.
    gt = seconds(0.20)
    env = np.sin(np.pi * gt / 0.20) ** 1.45
    pitch = np.where(
        gt < 0.095,
        460.0 * np.exp(-5.4 * gt),
        275.0 + 420.0 * (np.maximum(0.0, gt - 0.095) / 0.105) ** 1.15,
    )
    gp = 2.0 * np.pi * np.cumsum(pitch) / RATE
    gulp = (0.82 * np.sin(gp) + 0.18 * np.sin(2.0 * gp)) * env
    # Scale gulp gently relative to the crunches so it blends naturally.
    crunch_peak = np.max(np.abs(track)) + 1e-9
    place(track, gulp * (crunch_peak * 0.72), 1.07)
    return track, REMINDER_TARGET_AW_DB


def sleeping():
    rng = np.random.default_rng(42)
    track = np.zeros(int(round(3.30 * RATE)))
    step = 0.235
    # E5 E5 G5, E5 E5 G5: opening of Brahms' Wiegenlied (public domain, 1868).
    notes = (
        (659.25, 0.0, 0.76, 0.62, 0.34),
        (659.25, 1.0, 0.84, 0.62, 0.36),
        (783.99, 2.0, 1.02, 1.48, 0.60),
        (659.25, 5.0, 0.72, 0.62, 0.34),
        (659.25, 6.0, 0.82, 0.62, 0.36),
        (783.99, 7.0, 0.96, 1.56, 0.66),
    )
    for pitch, at, accent, dur, ring in notes:
        place(track, music_box_tine(pitch, dur, ring=ring, accent=accent, rng=rng), 0.04 + at * step)
    track = comb_tail(track, delays_ms=(33.0, 47.0, 67.0), gains=(0.16, 0.12, 0.08), damp=0.70)
    return track, REMINDER_TARGET_AW_DB


# ---- Character action / physics effect sounds (SoundLibrary.EffectBytes) ----


def icy_breeze():
    """Airy swept wind gust layered with delicate crystalline sparkle tones (~1.40 s)."""
    rng = np.random.default_rng(2026)
    length = 1.40
    t = seconds(length)
    n = len(t)
    raw = rng.standard_normal(n)

    # Blend three overlapping swept-feel noise bands along an envelope matching Icy Breeze.
    low_gust = band(raw, 360.0, 1200.0, order=3)
    mid_whoosh = band(raw, 900.0, 2600.0, order=3)
    high_air = band(raw, 2200.0, 5600.0, order=3)

    env_attack = np.clip(t / 0.22, 0.0, 1.0)
    env_body = np.sin(np.pi * np.clip(t / length, 0.0, 1.0)) ** 0.85
    # Swell forward quickly, then taper briskly into an airy tail.
    gust_env = (0.5 - 0.5 * np.cos(np.pi * env_attack)) * np.exp(-np.maximum(0.0, t - 0.22) / 0.44) * env_body
    mid_env = gust_env * (0.45 + 0.55 * np.sin(np.pi * np.clip((t - 0.05) / 1.15, 0.0, 1.0)))
    high_env = gust_env * np.clip((t - 0.04) / 0.28, 0.0, 1.0) * np.exp(-np.maximum(0.0, t - 0.30) / 0.52)

    wind = (
        0.58 * low_gust / (np.max(np.abs(low_gust)) + 1e-9) * gust_env
        + 0.72 * mid_whoosh / (np.max(np.abs(mid_whoosh)) + 1e-9) * mid_env
        + 0.38 * high_air / (np.max(np.abs(high_air)) + 1e-9) * high_env
    )

    # Delicate crystalline shimmer notes drifting through the gust.
    sparkles = (2093.0, 2637.0, 3136.0, 3520.0, 4186.0, 4698.6)
    track = wind.copy()
    for i in range(10):
        at = 0.08 + i * 0.105 + rng.uniform(-0.025, 0.025)
        freq = sparkles[int(rng.integers(0, len(sparkles)))] * rng.uniform(0.996, 1.004)
        st = seconds(0.24)
        spark = np.sin(2.0 * np.pi * freq * st) * np.exp(-st / 0.075)
        spark += 0.25 * np.sin(2.0 * np.pi * (freq * 1.5) * st) * np.exp(-st / 0.040)
        place(track, cosine_fade(spark, 0.004, 0.03) * rng.uniform(0.055, 0.105), at)

    track = comb_tail(track, delays_ms=(27.0, 41.0), gains=(0.14, 0.09), damp=0.55)
    return track, -17.0


def wall_bonk():
    """Soft, cushioned, playful rubbery thud with brief puff and gentle tinkle (~0.30 s)."""
    rng = np.random.default_rng(303)
    length = 0.30
    t = seconds(length)
    # Pitched soft rubbery thud dropping quickly from ~195 Hz to ~92 Hz.
    freq = 92.0 + 108.0 * np.exp(-t / 0.042)
    phase = 2.0 * np.pi * np.cumsum(freq) / RATE
    body = (0.90 * np.sin(phase) + 0.18 * np.sin(2.0 * phase) * np.exp(-t / 0.045)) * np.exp(-t / 0.085)

    # Brief cushioned air puff at impact.
    puff_len = int(0.095 * RATE)
    pt = np.arange(puff_len) / RATE
    puff = band(rng.standard_normal(puff_len), 260.0, 1450.0, order=2) * np.exp(-pt / 0.028)
    puff = puff / (np.max(np.abs(puff)) + 1e-9) * 0.22

    # Tiny soft high sparkle/tinkle tail for the cartoonish dizzy feeling.
    tinkle = (
        0.045 * np.sin(2.0 * np.pi * 1567.98 * t) * np.exp(-t / 0.09)
        + 0.032 * np.sin(2.0 * np.pi * 2093.00 * t) * np.exp(-np.maximum(0.0, t - 0.022) / 0.075) * (t >= 0.022)
    )

    track = body * 0.92 + tinkle
    track[:puff_len] += puff
    track = cosine_fade(track, 0.002, 0.025)
    # Bass-heavy thuds lose ~10-12 dB under A-weighting, so keep the target lower
    # so the soft cushioned impact stays warm without heavy limiting.
    return track, -25.0


def thunderbolt():
    """Brief static charge ticks into a crisp electric snap and decaying crackle (~1.00 s)."""
    rng = np.random.default_rng(7373)
    length = 1.00
    t = seconds(length)
    track = np.zeros_like(t)

    # 1. Static charge buildup (0.00 - 0.21 s): rising crisp micro-ticks and gentle hum.
    for i, at in enumerate((0.02, 0.065, 0.105, 0.140, 0.172, 0.195)):
        tick_len = 0.014
        tt = seconds(tick_len)
        tick = band(rng.standard_normal(len(tt)), 2200.0 + i * 320.0, 8800.0, order=2)
        tick *= np.exp(-tt / 0.0032) * (0.20 + 0.06 * i)
        place(track, tick, at)
    hum_mask = (t <= 0.22).astype(np.float64)
    hum_freq = 180.0 + 920.0 * (np.clip(t / 0.22, 0.0, 1.0) ** 1.6)
    hum = np.sin(2.0 * np.pi * np.cumsum(hum_freq) / RATE) * (np.clip(t / 0.22, 0.0, 1.0) ** 1.8) * hum_mask * 0.16
    track += hum

    # 2. Discharge snap (0.21 s): sharp broadband crack + quick resonant electric arc.
    dt_arc = np.maximum(0.0, t - 0.21)
    active = (t >= 0.21).astype(np.float64)
    crack = band(rng.standard_normal(len(t)), 900.0, 9500.0, order=2) * np.exp(-dt_arc / 0.045) * active
    buzz_f = 135.0 + 60.0 * np.sin(2.0 * np.pi * 43.0 * dt_arc)
    bp = 2.0 * np.pi * np.cumsum(buzz_f) / RATE
    buzz = (0.55 * np.sin(bp) + 0.28 * np.sin(2.0 * bp) + 0.17 * np.sin(3.0 * bp))
    buzz = band(buzz, 180.0, 2600.0, order=2) * np.exp(-dt_arc / 0.22) * active
    punch = np.sin(2.0 * np.pi * np.cumsum(65.0 + 185.0 * np.exp(-dt_arc / 0.025)) / RATE) * np.exp(-dt_arc / 0.09) * active

    # 3. Decaying static crackle tail (0.26 - 0.94 s).
    for i in range(18):
        at = 0.25 + rng.uniform(0.0, 0.62)
        fade_k = np.exp(-(at - 0.25) / 0.26)
        sz = rng.uniform(0.0025, 0.0085)
        ct = seconds(sz * 4.5)
        pop = band(rng.standard_normal(len(ct)), 1900.0, 9200.0, order=2) * np.exp(-ct / sz)
        pop = pop / (np.max(np.abs(pop)) + 1e-9) * rng.uniform(0.14, 0.36) * fade_k
        place(track, pop, at)

    track += crack * 0.95 + buzz * 0.58 + punch * 0.65
    track = cosine_fade(track, 0.002, 0.045)
    return track, -16.5


def surf_swell():
    """Rising ocean wave whoosh with bubbly crest pops and soft foam decay (~1.80 s)."""
    rng = np.random.default_rng(7101)
    length = 1.80
    t = seconds(length)
    raw = rng.standard_normal(len(t))

    deep_rumble = band(raw, 110.0, 480.0, order=3)
    mid_roll = band(raw, 400.0, 1650.0, order=3)
    foam_hiss = band(raw, 1500.0, 5800.0, order=3)

    rise = 0.5 - 0.5 * np.cos(np.pi * np.clip(t / 0.55, 0.0, 1.0))
    taper = np.exp(-np.maximum(0.0, t - 0.55) / 0.62)
    env = rise * taper * np.sin(np.pi * np.clip(t / length, 0.0, 1.0)) ** 0.55
    foam_env = (
        (0.5 - 0.5 * np.cos(np.pi * np.clip((t - 0.18) / 0.45, 0.0, 1.0)))
        * (t >= 0.18)
        * np.exp(-np.maximum(0.0, t - 0.63) / 0.55)
    )

    track = (
        0.58 * deep_rumble / (np.max(np.abs(deep_rumble)) + 1e-9) * env
        + 0.72 * mid_roll / (np.max(np.abs(mid_roll)) + 1e-9) * env
        + 0.46 * foam_hiss / (np.max(np.abs(foam_hiss)) + 1e-9) * foam_env
    )

    # Playful bubbly pops riding the crest.
    for i in range(14):
        at = 0.22 + rng.uniform(0.0, 1.25)
        dur = rng.uniform(0.032, 0.060)
        bt = seconds(dur)
        f0 = rng.uniform(340.0, 760.0)
        fp = 2.0 * np.pi * np.cumsum(f0 * (1.0 + 1.45 * (bt / dur) ** 1.3)) / RATE
        bub = np.sin(fp) * np.sin(np.pi * bt / dur) ** 1.5
        place(track, bub * rng.uniform(0.055, 0.12), at)

    track = comb_tail(track, delays_ms=(31.0, 47.0), gains=(0.14, 0.09), damp=0.62)
    track = cosine_fade(track, 0.004, 0.06)
    return track, -17.0


def water_splash():
    """Playful splash burst paired with a cute rising water bloop (~0.42 s)."""
    rng = np.random.default_rng(7102)
    length = 0.42
    t = seconds(length)
    raw = rng.standard_normal(len(t))

    spray = band(raw, 700.0, 6200.0, order=3) * np.exp(-t / 0.085)
    low_plop = band(raw, 200.0, 950.0, order=2) * np.exp(-t / 0.065)
    track = (
        0.75 * spray / (np.max(np.abs(spray)) + 1e-9)
        + 0.45 * low_plop / (np.max(np.abs(low_plop)) + 1e-9)
    )

    # Cute rising water bloop.
    bt = seconds(0.11)
    fp = 2.0 * np.pi * np.cumsum(310.0 + 620.0 * (bt / 0.11) ** 1.25) / RATE
    bloop = np.sin(fp) * np.sin(np.pi * bt / 0.11) ** 1.35 * 0.42
    place(track, bloop, 0.025)

    # Two tiny droplet pops on the tail.
    for at, f0 in ((0.12, 680.0), (0.19, 860.0)):
        dt = seconds(0.045)
        dp = 2.0 * np.pi * np.cumsum(f0 + 480.0 * (dt / 0.045)) / RATE
        place(track, np.sin(dp) * np.sin(np.pi * dt / 0.045) ** 1.5 * 0.16, at)

    track = cosine_fade(track, 0.002, 0.03)
    return track, -16.8


def body_slam():
    """Heavy resonant pitch-drop floor thump with warm sub-boom and dusty rumble (~0.62 s)."""
    rng = np.random.default_rng(7575)
    length = 0.62
    t = seconds(length)

    # Heavy belly-impact pitch drop from 140 Hz down to 42 Hz with warm sub-boom.
    freq = 42.0 + 98.0 * np.exp(-t / 0.055)
    phase = 2.0 * np.pi * np.cumsum(freq) / RATE
    thump = (
        0.95 * np.sin(phase) * np.exp(-t / 0.145)
        + 0.34 * np.sin(0.5 * phase + 0.2) * np.exp(-t / 0.19)
        + 0.18 * np.sin(2.0 * phase) * np.exp(-t / 0.065)
    )

    # Brief dusty impact rumble burst at touchdown.
    raw = rng.standard_normal(len(t))
    rumble = band(raw, 80.0, 620.0, order=3) * np.exp(-t / 0.115)
    rumble = rumble / (np.max(np.abs(rumble)) + 1e-9) * 0.42
    dust = band(raw, 700.0, 2600.0, order=2) * np.exp(-t / 0.075)
    dust = dust / (np.max(np.abs(dust)) + 1e-9) * 0.14

    track = thump + rumble + dust

    # Subtle springy secondary floor rattle matching the rebound hop.
    rt = seconds(0.18)
    rfreq = 55.0 + 48.0 * np.exp(-rt / 0.045)
    rphase = 2.0 * np.pi * np.cumsum(rfreq) / RATE
    rebound = np.sin(rphase) * np.exp(-rt / 0.055) * 0.22
    place(track, cosine_fade(rebound, 0.004, 0.03), 0.24)

    track = cosine_fade(track, 0.002, 0.045)
    return track, -20.0


REMINDER_SOUNDS = (
    ("chime", chime),
    ("alarm", alarm),
    ("eating", eating),
    ("sleeping", sleeping),
)

EFFECT_SOUNDS = (
    ("icy_breeze", icy_breeze),
    ("wall_bonk", wall_bonk),
    ("thunderbolt", thunderbolt),
    ("surf_swell", surf_swell),
    ("water_splash", water_splash),
    ("body_slam", body_slam),
)


def master(track, target_aw_db):
    """DC removal, raised-cosine fades, A-weighted loudness match, soft ceiling, zero endpoints."""
    out = track.astype(np.float64).copy()
    out -= np.mean(out)
    out = cosine_fade(out, 0.003, 0.018)

    current_aw_db = a_weighted_active_rms_db(out)
    gain = 10.0 ** ((target_aw_db - current_aw_db) / 20.0)
    out *= gain
    out = soft_limit(out, ceiling=PEAK_CEILING)
    out -= np.mean(out)
    # Re-apply a tiny edge taper and guarantee exact zero start/end samples.
    out = cosine_fade(out, 0.001, 0.004)
    out[0] = 0.0
    out[-1] = 0.0
    # Final safety clamp strictly within ceiling.
    peak = np.max(np.abs(out))
    if peak > PEAK_CEILING:
        out *= PEAK_CEILING / peak
    return out


def write_wav(path, track):
    samples = np.round(np.clip(track, -1.0, 1.0) * 32767.0).astype("<i2")
    data = samples.tobytes()
    with open(path, "wb") as file:
        file.write(b"RIFF" + struct.pack("<I", 36 + len(data)) + b"WAVE")
        file.write(b"fmt " + struct.pack("<IHHIIHH", 16, 1, 1, RATE, RATE * 2, 2, 16))
        file.write(b"data" + struct.pack("<I", len(data)) + data)
    return len(samples) / RATE


def main():
    folder = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
    os.makedirs(folder, exist_ok=True)
    for label, group in (("reminder", REMINDER_SOUNDS), ("effect", EFFECT_SOUNDS)):
        for name, make in group:
            raw_track, target_db = make()
            mastered = master(raw_track, target_db)
            length = write_wav(os.path.join(folder, name + ".wav"), mastered)
            aw_db = a_weighted_active_rms_db(mastered)
            peak_db = 20.0 * np.log10(max(np.max(np.abs(mastered)), 1e-12))
            print(f"[{label:8s}] {name}.wav: {length:.2f}s  peak={peak_db:6.2f} dBFS  awRMS={aw_db:6.2f} dBFS")


if __name__ == "__main__":
    main()
