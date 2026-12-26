#!/usr/bin/env python3
"""Losslessly patch animated WebP frame durations (ANMF chunks) in-place.

Modifies ONLY the 3-byte little-endian millisecond duration field inside each
RIFF/WEBP `ANMF` chunk. Zero pixels, alpha bytes, VP8/VP8L bitstreams, or
container sizes are changed.

Examples:
    # Preview retiming across the newer Pokemon packs
    python tools/retime_webp.py --apply-pokemon-presets --dry-run

    # Apply retiming and verify pixel-identical decoding
    python tools/retime_webp.py --apply-pokemon-presets --verify-pixels

    # Retime a single clip by scale factor or explicit per-frame durations
    python tools/retime_webp.py characters/pikachu/sleep.webp --scale 2.5
    python tools/retime_webp.py characters/pikachu/idle.webp --durations 1200,190,175,175,175,175,175,175,175,175,175,190
"""

from __future__ import annotations

import argparse
import hashlib
import os
import struct
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CHARACTERS_DIR = ROOT / "characters"


def parse_anmf_offsets(data: bytes) -> list[tuple[int, int]]:
    """Return list of (duration_byte_offset, duration_ms) for every ANMF chunk."""
    if len(data) < 12 or data[:4] != b"RIFF" or data[8:12] != b"WEBP":
        raise ValueError("Not a valid RIFF/WEBP file")
    pos = 12
    entries: list[tuple[int, int]] = []
    while pos + 8 <= len(data):
        fourcc = data[pos : pos + 4]
        size = struct.unpack("<I", data[pos + 4 : pos + 8])[0]
        if fourcc == b"ANMF":
            if pos + 8 + 16 > len(data) or size < 16:
                raise ValueError(f"Truncated ANMF chunk at offset {pos}")
            dur_off = pos + 8 + 12
            dur = data[dur_off] | (data[dur_off + 1] << 8) | (data[dur_off + 2] << 16)
            entries.append((dur_off, dur))
        pos += 8 + size + (size & 1)
    return entries


def read_durations(path: Path) -> list[int]:
    return [dur for _, dur in parse_anmf_offsets(path.read_bytes())]


def patch_durations_bytes(data: bytes, new_durations: list[int]) -> bytes:
    """Return a copy of `data` with ONLY the 3-byte ANMF duration fields updated."""
    entries = parse_anmf_offsets(data)
    if len(entries) != len(new_durations):
        raise ValueError(
            f"Frame count mismatch: file has {len(entries)} ANMF frames, got {len(new_durations)} durations"
        )
    buf = bytearray(data)
    for (off, _), dur in zip(entries, new_durations):
        if not (11 <= dur <= 0xFFFFFF):
            raise ValueError(f"Duration {dur} ms out of safe range [11, 16777215]")
        buf[off] = dur & 0xFF
        buf[off + 1] = (dur >> 8) & 0xFF
        buf[off + 2] = (dur >> 16) & 0xFF

    # Defensive invariant: prove zero non-duration bytes changed (fast C-speed slice check).
    if len(buf) != len(data):
        raise AssertionError("File length changed during in-place ANMF patch")
    prev = 0
    for off, _ in entries:
        if buf[prev:off] != data[prev:off]:
            raise AssertionError(f"Unexpected modification before byte {off}")
        prev = off + 3
    if buf[prev:] != data[prev:]:
        raise AssertionError(f"Unexpected modification after byte {prev}")
    return bytes(buf)


def pixel_digest(path: Path) -> str:
    """Hash every decoded RGBA frame to prove pixel-identical output."""
    from PIL import Image

    h = hashlib.sha256()
    with Image.open(path) as im:
        n = getattr(im, "n_frames", 1)
        h.update(str((n, im.size)).encode("ascii"))
        for i in range(n):
            im.seek(i)
            h.update(im.convert("RGBA").tobytes())
    return h.hexdigest()


# ---- Curated Pokemon pack timing curves ----

GEN1_AND_SNORLAX = ("bulbasaur", "charmander", "squirtle", "pikachu", "eevee", "snorlax")
GEN1_WALK_SLUGS = ("bulbasaur", "charmander", "squirtle", "pikachu", "eevee")

WALK_8 = [170] * 8                                                            # 1.36s (rebuilt 8f Pikachu walk)
WALK_12 = [115] * 12                                                          # 1.38s (relaxed 12f Gen-1 walks)
SNORLAX_WALK_12 = [130] * 12                                                  # 1.56s (heavy leisurely Snorlax stroll)
DEERLING_WALK_16 = [85] * 16                                                  # 1.36s (relaxed 16f Deerling trot)
IDLE_12 = [1200, 190, 175, 175, 175, 175, 175, 175, 175, 175, 175, 190]       # 3.16s
SIT_12 = [1600, 220, 210, 210, 210, 210, 210, 210, 210, 210, 210, 220]        # 3.93s
SLEEP_12 = [560, 330, 270, 250, 270, 320, 560, 330, 270, 250, 270, 320]       # 4.00s
SLEEP_16 = [420, 280, 220, 200, 190, 200, 220, 270, 420, 280, 220, 200, 190, 200, 220, 270]  # 4.00s

YAWN_12 = [180, 190, 200, 220, 250, 320, 320, 250, 220, 200, 190, 180]        # 2.72s
LOOK_12 = [240, 180, 220, 280, 220, 180, 200, 180, 220, 280, 220, 200]        # 2.60s
STORY_ACTION_16 = [200, 175, 175, 175, 175, 175, 190, 200, 200, 190, 175, 175, 175, 175, 175, 210]  # 2.91s

THUNDERBOLT_ACTION_16 = [140, 130, 130, 140, 170, 190, 190, 150, 140, 130, 130, 130, 130, 130, 130, 160]  # 2.32s

# Frame-verified storytelling beat holds for Pikachu's 16f narrative actions (main beats in F1-F8).
PIKACHU_SNEEZE_16 = [200, 280, 320, 380, 440, 540, 420, 340, 260, 220, 220, 200, 240, 200, 180, 220]       # 4.66s
PIKACHU_KETCHUP_16 = [200, 340, 360, 460, 380, 360, 520, 480, 380, 240, 220, 220, 280, 220, 200, 220]      # 5.08s

# Frame-verified storytelling beat holds for Bulbasaur, Squirtle, Eevee, and Snorlax 16f narrative actions.
BULBASAUR_BERRY_VINE_16 = [200, 340, 280, 360, 300, 460, 540, 360, 340, 360, 240, 200, 220, 220, 180, 220] # 4.82s
BULBASAUR_SUNBEAM_16 = [200, 240, 320, 380, 460, 480, 500, 420, 340, 320, 320, 240, 240, 200, 200, 220]    # 5.08s
SQUIRTLE_SHELL_PEEK_16 = [200, 340, 260, 380, 460, 520, 300, 400, 280, 340, 320, 200, 200, 220, 180, 220]  # 4.82s
SQUIRTLE_SUNGLASSES_16 = [200, 380, 320, 480, 460, 520, 360, 460, 300, 340, 220, 200, 220, 220, 180, 200]  # 5.06s
EEVEE_FLUFF_SHAKE_16 = [200, 300, 280, 240, 190, 180, 200, 190, 220, 520, 340, 300, 300, 240, 200, 220]    # 4.12s
EEVEE_RIBBON_CHASE_16 = [200, 340, 320, 260, 280, 280, 260, 280, 280, 480, 440, 300, 340, 240, 200, 200]   # 4.70s
SNORLAX_SNACK_FEAST_16 = [200, 240, 340, 380, 420, 380, 500, 320, 260, 240, 220, 440, 420, 380, 220, 240]  # 5.20s

# Frame-verified storytelling beat holds for Deerling's 16f actions (action_run stays 1.36s for travel sync).
DEERLING_TAKE_DOWN_16 = [150, 160, 180, 200, 240, 140, 140, 320, 260, 200, 180, 300, 280, 160, 150, 180]   # 3.24s
DEERLING_NOD_OFF_16 = [200, 240, 260, 300, 340, 480, 500, 480, 440, 280, 320, 280, 320, 320, 200, 220]     # 5.18s
DEERLING_SNEEZE_16 = [180, 220, 240, 260, 300, 320, 360, 340, 320, 300, 320, 220, 320, 200, 180, 200]      # 4.28s
DEERLING_GRAZE_16 = [180, 240, 260, 340, 380, 280, 300, 300, 320, 420, 440, 240, 320, 240, 180, 200]       # 4.64s
DEERLING_BUTTERFLY_16 = [200, 240, 260, 280, 300, 360, 420, 440, 360, 380, 380, 280, 320, 300, 220, 220]   # 4.96s
DEERLING_PLAY_KICK_16 = [180, 200, 240, 260, 170, 180, 220, 240, 220, 200, 220, 340, 320, 200, 180, 200]   # 3.57s

# Frame-verified storytelling beat holds for Charmander's 16f clips (main beats are in F1-F8).
CHARMANDER_MARSHMALLOW_16 = [220, 420, 520, 560, 460, 580, 540, 360, 320, 200, 240, 200, 260, 200, 200, 240]  # 5.52s
CHARMANDER_SMOKE_COUGH_16 = [220, 340, 380, 460, 460, 480, 380, 520, 460, 340, 240, 200, 220, 240, 200, 220]  # 5.36s
CHARMANDER_FIRE_SPIN_16 = [150, 175, 220, 240, 220, 210, 230, 170, 160, 160, 150, 150, 160, 160, 150, 155]    # 2.86s
CHARMANDER_DRAGON_BREATH_16 = [150, 260, 230, 230, 240, 210, 220, 170, 160, 160, 150, 150, 200, 170, 150, 155]  # 3.00s

FAST_DANCE_16_CLIPS = {
    "dance_quick_attack",
    "dance_volt_tackle",
    "dance_flame_charge",
    "dance_rapid_spin",
    "dance_rollout",
    "dance_zoomies",
}


def scaled(durs: list[int], factor: float) -> list[int]:
    return [max(20, int(round(d * factor))) for d in durs]


def target_durations_for_pokemon_clip(slug: str, clip: str, current: list[int]) -> list[int] | None:
    """Return new per-frame durations (ms) for a clip, or None to leave untouched."""
    n = len(current)

    if slug == "piplup":
        # Keep action_surf untouched because character.json syncs wave kinematics to 3.90s.
        if clip == "walk" and n == 18:
            return [60] * 18  # 1.08s (relaxed cute waddle vs 0.60s)
        if clip == "drag" and n == 12:
            return [65] * 12  # 0.78s (vs 0.40s)
        if clip == "fall" and n == 8:
            return [85] * 8   # 0.68s (vs 0.27s)
        if clip == "dance" and n == 30:
            return [45] * 30  # 1.35s (vs 1.00s)
        return None

    # Never alter drag/fall on Gen-1/Snorlax/Deerling; walks use the relaxed 1.36-1.56s stroll cadence.
    if clip in ("drag", "fall"):
        return None
    if clip == "walk":
        if slug in GEN1_WALK_SLUGS:
            if n == 8:
                return list(WALK_8)
            if n == 12:
                return list(WALK_12)
        if slug == "snorlax" and n == 12:
            return list(SNORLAX_WALK_12)
        if slug == "deerling" and n == 16:
            return list(DEERLING_WALK_16)
        return None

    if slug in GEN1_AND_SNORLAX:
        if clip == "idle" and n == 12:
            return list(IDLE_12)
        if clip == "sit" and n == 12:
            return list(SIT_12)
        if clip == "sleep" and n == 12:
            return list(SLEEP_12)
        if clip == "dance_spin" and n == 12:
            return [105] * 12  # 1.26s
        if clip in ("dance", "dance_happy_bounce", "dance_star_jump") and n == 12:
            return [115] * 12  # 1.38s
        if clip == "dance_belly_drum" and n == 12:
            return [165] * 12  # 1.98s
        if slug == "charmander" and clip == "dance_fire_spin" and n == 16:
            return list(CHARMANDER_FIRE_SPIN_16)
        if slug == "charmander" and clip == "dance_dragon_breath" and n == 16:
            return list(CHARMANDER_DRAGON_BREATH_16)
        if slug == "pikachu" and clip in ("dance_tail_whip", "dance_electro_ball") and n == 12:
            return [150] * 12  # 1.80s
        if clip.startswith("dance_") and n == 16:
            return [115] * 16 if clip in FAST_DANCE_16_CLIPS else [135] * 16  # 1.84s / 2.16s
        if clip == "action_yawn" and n == 12:
            return list(YAWN_12)
        if clip == "action_look_around" and n == 12:
            return list(LOOK_12)
        if slug == "bulbasaur" and clip == "action_berry_vine" and n == 16:
            return list(BULBASAUR_BERRY_VINE_16)
        if slug == "bulbasaur" and clip == "action_sunbeam_bask" and n == 16:
            return list(BULBASAUR_SUNBEAM_16)
        if slug == "charmander" and clip == "action_campfire_marshmallow" and n == 16:
            return list(CHARMANDER_MARSHMALLOW_16)
        if slug == "charmander" and clip == "action_smoke_cough" and n == 16:
            return list(CHARMANDER_SMOKE_COUGH_16)
        if slug == "squirtle" and clip == "action_shell_peek" and n == 16:
            return list(SQUIRTLE_SHELL_PEEK_16)
        if slug == "squirtle" and clip == "action_sunglasses_strut" and n == 16:
            return list(SQUIRTLE_SUNGLASSES_16)
        if slug == "pikachu" and clip == "action_thunderbolt" and n == 16:
            return list(THUNDERBOLT_ACTION_16)
        if slug == "pikachu" and clip == "action_static_sneeze" and n == 16:
            return list(PIKACHU_SNEEZE_16)
        if slug == "pikachu" and clip == "action_ketchup_bottle" and n == 16:
            return list(PIKACHU_KETCHUP_16)
        if slug == "eevee" and clip == "action_fluff_shake" and n == 16:
            return list(EEVEE_FLUFF_SHAKE_16)
        if slug == "eevee" and clip == "action_ribbon_chase" and n == 16:
            return list(EEVEE_RIBBON_CHASE_16)
        if slug == "snorlax" and clip == "action_snack_feast" and n == 16:
            return list(SNORLAX_SNACK_FEAST_16)
        if slug == "snorlax" and clip == "action_body_slam" and n == 12:
            return None  # Already tuned to 2.09s custom jump/hang/slam curve
        if clip.startswith("action_") and n == 16:
            return list(STORY_ACTION_16)
        return None

    if slug == "deerling":
        # Keep action_run untouched because character.json has explicit travel timestamps for 1.36s.
        if clip == "action_run":
            return None
        if clip == "idle" and n == 16:
            return [900] + current[1:]  # ~3.15s
        if clip == "sit" and n == 17:
            return [1200] + current[1:]  # ~3.60s
        if clip == "sleep" and n == 16:
            return list(SLEEP_16)  # 4.00s
        if clip == "dance_spin" and n == 16:
            return [100] * 16  # 1.60s
        if clip == "dance_trot_happy" and n == 16:
            return [105] * 16  # 1.68s
        if clip == "dance_bounce" and n == 12:
            return [115] * 12  # 1.38s
        if clip in (
            "dance_zoomies",
            "dance_happy",
            "dance_star_jump",
            "dance_petal_shake",
            "dance_frolic",
            "dance_foreleg_stamp",
        ) and n == 16:
            return [115] * 16  # 1.84s
        if clip == "action_sig_take_down" and n == 16:
            return list(DEERLING_TAKE_DOWN_16)
        if clip == "action_nod_off" and n == 16:
            return list(DEERLING_NOD_OFF_16)
        if clip == "action_sneeze" and n == 16:
            return list(DEERLING_SNEEZE_16)
        if clip == "action_graze_nibble" and n == 16:
            return list(DEERLING_GRAZE_16)
        if clip == "action_butterfly_watch" and n == 16:
            return list(DEERLING_BUTTERFLY_16)
        if clip == "action_play_kick" and n == 16:
            return list(DEERLING_PLAY_KICK_16)
        return None

    return None


def apply_to_file(path: Path, new_durs: list[int], dry_run: bool, verify_pixels: bool) -> tuple[list[int], list[int]]:
    raw = path.read_bytes()
    old_durs = [d for _, d in parse_anmf_offsets(raw)]
    if old_durs == new_durs:
        return old_durs, new_durs
    patched = patch_durations_bytes(raw, new_durs)
    if dry_run:
        return old_durs, new_durs

    before_hash = pixel_digest(path) if verify_pixels else None
    tmp = path.with_suffix(".webp.tmp")
    tmp.write_bytes(patched)
    os.replace(tmp, path)
    if verify_pixels:
        after_hash = pixel_digest(path)
        if before_hash != after_hash:
            raise AssertionError(f"Pixel hash changed for {path}!")
    # Confirm patched durations read back identically.
    if read_durations(path) != new_durs:
        raise AssertionError(f"Read-back duration mismatch for {path}!")
    return old_durs, new_durs


def main() -> int:
    ap = argparse.ArgumentParser(description="Losslessly re-time animated WebP ANMF frame durations.")
    ap.add_argument("file", nargs="?", type=Path, help="Single .webp file to retime")
    ap.add_argument("--durations", help="Comma-separated per-frame durations in ms (or one value for all frames)")
    ap.add_argument("--scale", type=float, help="Multiply every frame duration by this factor")
    ap.add_argument("--apply-pokemon-presets", action="store_true", help="Apply curated retiming to the 7 newer Pokemon packs")
    ap.add_argument("--packs", help="Optional comma-separated pack slugs when using --apply-pokemon-presets")
    ap.add_argument("--dry-run", action="store_true", help="Print planned changes without writing files")
    ap.add_argument("--verify-pixels", action="store_true", help="Decode before & after to prove bit-identical pixels")
    args = ap.parse_args()

    if args.apply_pokemon_presets:
        slugs = (
            [s.strip() for s in args.packs.split(",") if s.strip()]
            if args.packs
            else [*GEN1_AND_SNORLAX, "deerling", "piplup"]
        )
        changed = 0
        for slug in slugs:
            pack_dir = CHARACTERS_DIR / slug
            if not pack_dir.is_dir():
                print(f"WARN: pack not found: {pack_dir}", file=sys.stderr)
                continue
            print(f"\n=== {slug} ===")
            for webp in sorted(pack_dir.glob("*.webp")):
                clip = webp.stem
                cur = read_durations(webp)
                if len(cur) <= 1:
                    continue
                target = target_durations_for_pokemon_clip(slug, clip, cur)
                if target is None or target == cur:
                    continue
                old_d, new_d = apply_to_file(webp, target, args.dry_run, args.verify_pixels)
                changed += 1
                old_s = sum(old_d) / 1000.0
                new_s = sum(new_d) / 1000.0
                print(
                    f"  {clip:28s} {len(cur):2d}f | {old_s:4.2f}s -> {new_s:4.2f}s "
                    f"({min(new_d)}-{max(new_d)} ms)"
                )
        verb = "Would update" if args.dry_run else "Updated"
        print(f"\n{verb} {changed} WebP files" + (" (pixel-identical verified)" if (args.verify_pixels and not args.dry_run) else "") + ".")
        return 0

    if not args.file:
        ap.error("Provide a .webp file or --apply-pokemon-presets")

    cur = read_durations(args.file)
    if args.durations:
        parts = [int(x.strip()) for x in args.durations.split(",") if x.strip()]
        target = parts * len(cur) if len(parts) == 1 else parts
    elif args.scale:
        target = scaled(cur, args.scale)
    else:
        print(f"{args.file}: {len(cur)} frames, total={sum(cur)/1000:.2f}s, durations={cur}")
        return 0

    old_d, new_d = apply_to_file(args.file, target, args.dry_run, args.verify_pixels)
    print(f"{args.file}: {len(cur)}f | {sum(old_d)/1000:.2f}s -> {sum(new_d)/1000:.2f}s | {new_d}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
