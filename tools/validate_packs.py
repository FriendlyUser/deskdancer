#!/usr/bin/env python3
"""Validates DeskDancer character packs for structural integrity and palette drift.

Examples:
    python3 tools/validate_packs.py
    python3 tools/validate_packs.py --packs snorlax,eevee,bulbasaur,pikachu,squirtle,charmander --report-palette
"""
import argparse
import json
import math
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageSequence

REPO_ROOT = Path(__file__).resolve().parent.parent


def load_frames(path: Path) -> tuple[list[Image.Image], list[int]]:
    with Image.open(path) as im:
        fmt = (im.format or "").upper()
        frames = []
        durs = []
        for fr in ImageSequence.Iterator(im):
            frames.append(fr.convert("RGBA"))
            durs.append(int(fr.info.get("duration", 0)))
    if fmt == "WEBP" and len(frames) > 1:
        raw = path.read_bytes()
        anmf_durs = _parse_webp_anmf_durations(raw)
        if len(anmf_durs) == len(frames):
            durs = anmf_durs
    return frames, durs


def _parse_webp_anmf_durations(data: bytes) -> list[int]:
    """Reads true 24-bit integer-ms durations from WebP ANMF chunks."""
    if len(data) < 12 or data[:4] != b"RIFF" or data[8:12] != b"WEBP":
        return []
    pos = 12
    durs: list[int] = []
    n = len(data)
    while pos + 8 <= n:
        fourcc = data[pos : pos + 4]
        size = int.from_bytes(data[pos + 4 : pos + 8], "little")
        payload_start = pos + 8
        if fourcc == b"ANMF" and payload_start + 16 <= n:
            dur = int.from_bytes(data[payload_start + 12 : payload_start + 15], "little")
            durs.append(dur)
        pos = payload_start + size + (size & 1)
    return durs


def body_palette_summary(frames: list[Image.Image]) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Returns (p10, p50, p90) RGB percentiles of opaque foreground pixels."""
    chunks = []
    for fr in frames:
        arr = np.asarray(fr)
        px = arr[..., :3][arr[..., 3] > 200]
        if len(px):
            chunks.append(px)
    if not chunks:
        z = np.zeros(3, dtype=np.float32)
        return z, z, z
    all_px = np.concatenate(chunks, axis=0)
    if len(all_px) > 60000:
        all_px = all_px[:: max(1, len(all_px) // 60000)]
    return (
        np.percentile(all_px, 10, axis=0),
        np.percentile(all_px, 50, axis=0),
        np.percentile(all_px, 90, axis=0),
    )


def outer_edge_chroma_count(frames: list[Image.Image], key: str) -> int:
    total = 0
    for fr in frames:
        a = np.asarray(fr).astype(np.float32)
        al = a[..., 3]
        r, g, b = a[..., 0], a[..., 1], a[..., 2]
        if key == "green":
            ex = g - np.maximum(r, b)
        elif key == "magenta":
            ex = np.minimum(r, b) - g
        else:
            ex = b - np.maximum(r, g)
        total += int(((al > 128) & (ex > 45.0)).sum())
    return total


def validate_pack(pack_dir: Path, sounds_dir: Path, report_palette: bool, check_chroma: str | None, max_fringe: int) -> tuple[list[str], list[str]]:
    errors: list[str] = []
    warnings: list[str] = []
    cj_path = pack_dir / "character.json"
    if not cj_path.is_file():
        return [f"{pack_dir.name}: missing character.json"], warnings
    try:
        cj = json.loads(cj_path.read_text(encoding="utf-8"))
    except Exception as exc:
        return [f"{pack_dir.name}: invalid JSON in character.json: {exc}"], warnings

    clips = cj.get("clips")
    if not isinstance(clips, dict) or not clips:
        return [f"{pack_dir.name}: missing or empty 'clips' object"], warnings
    if "idle" not in clips:
        errors.append(f"{pack_dir.name}: missing required 'idle' clip")

    idle_p50: np.ndarray | None = None
    palette_rows: list[str] = []
    if report_palette and isinstance(clips.get("idle"), dict):
        idle_rel = clips["idle"].get("file")
        if isinstance(idle_rel, str) and idle_rel and (pack_dir / idle_rel).is_file():
            try:
                idle_frames, _ = load_frames(pack_dir / idle_rel)
                if idle_frames:
                    _, idle_p50, _ = body_palette_summary(idle_frames)
            except Exception:
                pass

    for clip_id, meta in clips.items():
        if not isinstance(meta, dict):
            errors.append(f"{pack_dir.name}/{clip_id}: clip entry must be an object")
            continue
        rel = meta.get("file")
        folder_rel = meta.get("folder")
        if isinstance(folder_rel, str) and folder_rel and not rel:
            fdir = pack_dir / folder_rel
            if not fdir.is_dir():
                errors.append(f"{pack_dir.name}/{clip_id}: missing folder '{folder_rel}'")
                continue
            imgs = sorted(p for p in fdir.iterdir() if p.is_file() and p.suffix.lower() in (".png", ".webp", ".jpg", ".jpeg"))
            if not imgs:
                errors.append(f"{pack_dir.name}/{clip_id}: folder '{folder_rel}' contains no images")
                continue
            for img_p in imgs:
                try:
                    fr_list, _ = load_frames(img_p)
                    if not fr_list or fr_list[0].getchannel("A").point(lambda v: 255 if v > 16 else 0).getbbox() is None:
                        errors.append(f"{pack_dir.name}/{clip_id}: empty image '{folder_rel}/{img_p.name}'")
                except Exception as exc:
                    errors.append(f"{pack_dir.name}/{clip_id}: failed to decode '{folder_rel}/{img_p.name}': {exc}")
            continue
        if not isinstance(rel, str) or not rel:
            errors.append(f"{pack_dir.name}/{clip_id}: missing 'file' or 'folder'")
            continue
        fpath = pack_dir / rel
        if not fpath.is_file():
            errors.append(f"{pack_dir.name}/{clip_id}: missing file '{rel}'")
            continue

        try:
            frames, durs = load_frames(fpath)
        except Exception as exc:
            errors.append(f"{pack_dir.name}/{clip_id}: failed to decode '{rel}': {exc}")
            continue
        if not frames:
            errors.append(f"{pack_dir.name}/{clip_id}: '{rel}' has 0 frames")
            continue
        cw, ch = frames[0].size
        is_sheet = ("frames" in meta) or ("fps" in meta and len(frames) == 1)
        for fi, fr in enumerate(frames):
            bb = fr.getchannel("A").point(lambda v: 255 if v > 16 else 0).getbbox()
            if bb is None:
                errors.append(f"{pack_dir.name}/{clip_id}: frame {fi} in '{rel}' is empty")

        if fpath.suffix.lower() == ".webp" and len(frames) > 1 and not is_sheet:
            if any(d <= 0 for d in durs):
                errors.append(f"{pack_dir.name}/{clip_id}: non-positive WebP frame duration(s) in '{rel}': {durs}")

        anchor = meta.get("anchor")
        if anchor is not None:
            if (
                not isinstance(anchor, list)
                or len(anchor) != 2
                or not all(isinstance(v, (int, float)) and math.isfinite(v) for v in anchor)
            ):
                errors.append(f"{pack_dir.name}/{clip_id}: invalid anchor {anchor!r}")
            elif not (0 <= anchor[0] <= cw * 2 and 0 <= anchor[1] <= ch * 2):
                warnings.append(f"{pack_dir.name}/{clip_id}: anchor {anchor} far outside {cw}x{ch}")

        interaction = meta.get("interaction")
        if isinstance(interaction, dict):
            tf = interaction.get("triggerFrame")
            if tf is None:
                tf = interaction.get("impactFrame")
            if tf is not None:
                if not isinstance(tf, int) or isinstance(tf, bool):
                    errors.append(f"{pack_dir.name}/{clip_id}: triggerFrame must be an integer, got {tf!r}")
                else:
                    frame_count = int(meta.get("frames", len(frames))) if is_sheet else len(frames)
                    if not (0 <= tf < frame_count):
                        errors.append(
                            f"{pack_dir.name}/{clip_id}: triggerFrame {tf} out of range for {frame_count} frames"
                        )

        sound = meta.get("sound")
        if isinstance(sound, str) and sound:
            if not (sounds_dir / sound).is_file() and not (pack_dir / sound).is_file():
                errors.append(f"{pack_dir.name}/{clip_id}: missing sound '{sound}'")

        if check_chroma and fpath.suffix.lower() == ".webp":
            fringe = outer_edge_chroma_count(frames, check_chroma)
            if fringe > max_fringe:
                errors.append(f"{pack_dir.name}/{clip_id}: {fringe} {check_chroma} fringe px (> {max_fringe})")

        if report_palette and fpath.suffix.lower() == ".webp":
            _, p50, _ = body_palette_summary(frames)
            if clip_id == "idle":
                idle_p50 = p50
                palette_rows.append(
                    f"  {clip_id:22s} n={len(frames):2d} medianRGB=[{int(p50[0]):3d}, {int(p50[1]):3d}, {int(p50[2]):3d}] (ref)"
                )
            else:
                delta = ""
                if idle_p50 is not None:
                    d = float(np.linalg.norm(p50 - idle_p50))
                    delta = f" dist={d:4.1f}"
                palette_rows.append(
                    f"  {clip_id:22s} n={len(frames):2d} medianRGB=[{int(p50[0]):3d}, {int(p50[1]):3d}, {int(p50[2]):3d}]{delta}"
                )

    if report_palette and palette_rows:
        print(f"=== {pack_dir.name} ===")
        for row in palette_rows:
            print(row)

    return errors, warnings


def main() -> None:
    parser = argparse.ArgumentParser(description="Validate DeskDancer character packs.")
    parser.add_argument("--packs", help="Comma-separated pack slugs to validate (default: all shipped packs)")
    parser.add_argument("--report-palette", action="store_true", help="Print foreground median RGB drift vs idle.webp")
    parser.add_argument("--check-chroma", choices=("green", "magenta", "blue"), help="Optional chroma fringe check for selected packs")
    parser.add_argument("--max-fringe", type=int, default=0, help="Max allowed fringe pixels when --check-chroma is set")
    args = parser.parse_args()

    chars_dir = REPO_ROOT / "characters"
    sounds_dir = REPO_ROOT / "sounds"
    if args.packs:
        pack_dirs = [chars_dir / s.strip() for s in args.packs.split(",") if s.strip()]
    else:
        pack_dirs = sorted(
            d for d in chars_dir.iterdir()
            if d.is_dir() and not d.name.startswith("_") and (d / "character.json").is_file()
        )

    all_errors: list[str] = []
    all_warnings: list[str] = []
    for pd in pack_dirs:
        errs, warns = validate_pack(pd, sounds_dir, args.report_palette, args.check_chroma, args.max_fringe)
        all_errors.extend(errs)
        all_warnings.extend(warns)

    for w in all_warnings:
        print(f"WARN: {w}")
    if all_errors:
        for e in all_errors:
            print(f"FAIL: {e}", file=sys.stderr)
        raise SystemExit(1)
    print(f"OK: validated {len(pack_dirs)} pack(s) with 0 error(s) and {len(all_warnings)} warning(s)")


if __name__ == "__main__":
    main()
