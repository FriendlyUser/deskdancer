#!/usr/bin/env python3
"""Builds characters/pikachu/walk.webp from a 4x2 chroma-green (#00FF00) sprite sheet.

Uses the 4 clean, distinct right-facing side-profile poses in row 1 (contact -> down ->
passing -> lifted), keys #00FF00 with border flood-fill + enclosed green pocket removal +
nearest-solid color decontamination, normalizes with a single scale factor matched to
characters/pikachu/idle.webp's standing height, grounds every frame on y = 471.0, and
encodes losslessly with Pillow.

Usage:
    python3 characters/pikachu/_source/build_walk.py <path-to-sheet.jpg-or-png>
"""
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter, ImageSequence
from scipy import ndimage

REPO_ROOT = Path(__file__).resolve().parent.parent.parent.parent
PACK_DIR = REPO_ROOT / "characters" / "pikachu"
CANVAS_SIZE = 512
TARGET_GROUND_Y = 471.0
CENTER_X = 256.0
# Use row 1 (frames 0..3) — 4 crisp, non-repeating stride poses flowing cleanly into each other.
SELECTED_CELLS = ((0, 0), (0, 1), (0, 2), (0, 3))
DURATIONS_MS = [125, 115, 125, 115]


def is_green_key(arr_int: np.ndarray) -> np.ndarray:
    r, g, b = arr_int[..., 0], arr_int[..., 1], arr_int[..., 2]
    return (g > 110) & ((g - np.maximum(r, b)) > 45)


def key_and_decontaminate(cell_rgb: np.ndarray) -> Image.Image:
    arr = cell_rgb.astype(np.int32)
    h, w, _ = arr.shape
    key = is_green_key(arr)

    # Flood background from borders + also strip any enclosed pure-green pockets (e.g. between arm/tail/body).
    lab, _ = ndimage.label(key)
    border = set(np.unique(np.concatenate([lab[0, :], lab[-1, :], lab[:, 0], lab[:, -1]]))) - {0}
    bg = np.isin(lab, list(border))
    strong_green = (arr[..., 1] > 140) & ((arr[..., 1] - np.maximum(arr[..., 0], arr[..., 2])) > 70)
    fg = ~(bg | strong_green)

    # Keep only the main character component (drops any JPEG specks).
    flab, fn = ndimage.label(fg)
    if fn == 0:
        raise RuntimeError("Empty cell after chroma keying")
    sizes = ndimage.sum(fg, flab, range(1, fn + 1))
    largest = int(np.argmax(sizes)) + 1
    fg = flab == largest
    fg = ndimage.binary_fill_holes(fg)

    # Remove 1 px outer fringe, then feather alpha slightly.
    solid = ndimage.binary_erosion(fg, iterations=1)
    # Soft matte around the outer edge for smooth anti-aliased rendering.
    alpha_mask = Image.fromarray((solid.astype(np.uint8) * 255)).filter(ImageFilter.GaussianBlur(0.6))
    alpha = np.asarray(alpha_mask, dtype=np.float32)

    # Suppress green spill on edge pixels & replace fringe RGB with nearest strictly interior solid pixel.
    interior = ndimage.binary_erosion(solid, iterations=2)
    # Ensure interior pixels themselves aren't green-tinted.
    interior = interior & ((arr[..., 1] - np.maximum(arr[..., 0], arr[..., 2])) < 20)
    _, indices = ndimage.distance_transform_edt(~interior, return_indices=True)
    decontam = arr.copy()
    edge_zone = ~interior
    # Replace RGB in transparent and thin outer-edge pixels with nearest clean interior color.
    decontam[edge_zone] = arr[indices[0][edge_zone], indices[1][edge_zone]]

    # Final clamp on remaining partial-alpha pixels against any green spill.
    r, g, b = decontam[..., 0], decontam[..., 1], decontam[..., 2]
    max_rb = np.maximum(r, b)
    spill = (g > max_rb + 12) & (alpha > 0)
    decontam[..., 1] = np.where(spill, max_rb + 12, g)

    # Set fully transparent pixels to zero RGB for optimal lossless WebP compression.
    alpha_u8 = np.clip(np.round(alpha), 0, 255).astype(np.uint8)
    rgb_u8 = np.clip(decontam, 0, 255).astype(np.uint8)
    rgb_u8[alpha_u8 == 0] = 0
    return Image.fromarray(np.dstack([rgb_u8, alpha_u8]), "RGBA")


def idle_standing_height() -> float:
    idle_path = PACK_DIR / "idle.webp"
    with Image.open(idle_path) as im:
        heights = []
        for fr in ImageSequence.Iterator(im):
            a = np.asarray(fr.convert("RGBA"))[..., 3]
            ys, _ = np.nonzero(a > 16)
            if len(ys):
                heights.append(int(ys.max() - ys.min() + 1))
    return float(np.median(heights))


def main() -> None:
    if len(sys.argv) < 2:
        raise SystemExit("Usage: build_walk.py <sheet-path>")
    sheet_path = Path(sys.argv[1]).resolve()
    sheet = Image.open(sheet_path).convert("RGB")
    sw, sh = sheet.size
    print(f"Loaded sheet: {sheet_path.name} ({sw}x{sh})")

    cols, rows = 4, 2
    cw, ch = sw // cols, sh // rows
    raw_frames: list[Image.Image] = []
    bboxes: list[tuple[int, int, int, int]] = []
    for r, c in SELECTED_CELLS:
        cell = sheet.crop((c * cw, r * ch, (c + 1) * cw, (r + 1) * ch))
        rgba = key_and_decontaminate(np.asarray(cell))
        bbox = rgba.getchannel("A").point(lambda v: 255 if v > 16 else 0).getbbox()
        if bbox is None:
            raise RuntimeError(f"Cell ({r}, {c}) is empty")
        raw_frames.append(rgba)
        bboxes.append(bbox)
        print(f"  cell ({r},{c}) bbox={bbox} w={bbox[2]-bbox[0]} h={bbox[3]-bbox[1]}")

    target_h = idle_standing_height()
    # Single scale factor using median frame height so all stride frames keep exact drawn proportions.
    med_h = float(np.median([b[3] - b[1] for b in bboxes]))
    scale = target_h / med_h
    print(f"Scale: target_h={target_h:.1f}, med_h={med_h:.1f}, k={scale:.4f}")

    # Single grounded bottom line per frame keeps feet planted cleanly on y = 471.0 (no floating).
    out_frames: list[Image.Image] = []
    centers_x: list[float] = []
    bottoms: list[int] = []
    green_fringe = 0
    magenta_px = 0
    for idx, (fr, b) in enumerate(zip(raw_frames, bboxes)):
        pad = 4
        x0, y0 = max(0, b[0] - pad), max(0, b[1] - pad)
        x1, y1 = min(fr.width, b[2] + pad), min(fr.height, b[3] + pad)
        crop = fr.crop((x0, y0, x1, y1))
        nw = max(1, int(round(crop.width * scale)))
        nh = max(1, int(round(crop.height * scale)))
        rs = crop.resize((nw, nh), Image.LANCZOS)

        bx = (b[0] - x0) * scale
        by = (b[1] - y0) * scale
        bw = (b[2] - b[0]) * scale
        bh = (b[3] - b[1]) * scale

        dx = int(round(CENTER_X - bw * 0.5 - bx))
        dy = int(round((TARGET_GROUND_Y - 1.0) - bh - by))
        canvas = Image.new("RGBA", (CANVAS_SIZE, CANVAS_SIZE), (0, 0, 0, 0))
        canvas.alpha_composite(rs, (dx, dy))

        arr = np.asarray(canvas)
        a = arr[..., 3]
        ys, xs = np.nonzero(a > 16)
        if xs.min() == 0 or ys.min() == 0 or xs.max() == CANVAS_SIZE - 1 or ys.max() == CANVAS_SIZE - 1:
            raise RuntimeError(f"Frame {idx} touches canvas edge: x={xs.min()}..{xs.max()} y={ys.min()}..{ys.max()}")
        solid = a > 128
        gf = solid & ((arr[..., 1].astype(np.int32) - np.maximum(arr[..., 0], arr[..., 2]).astype(np.int32)) > 40)
        mf = solid & (arr[..., 0] > 220) & (arr[..., 1] < 40) & (arr[..., 2] > 220)
        green_fringe += int(gf.sum())
        magenta_px += int(mf.sum())
        centers_x.append(float((xs.min() + xs.max()) * 0.5))
        bottoms.append(int(ys.max()))
        out_frames.append(canvas)
        print(f"  out f{idx}: box=({xs.min()}..{xs.max()}, {ys.min()}..{ys.max()}) w={xs.max()-xs.min()+1} h={ys.max()-ys.min()+1}")

    out_path = PACK_DIR / "walk.webp"
    out_frames[0].save(
        out_path,
        format="WEBP",
        save_all=True,
        append_images=out_frames[1:],
        duration=DURATIONS_MS,
        loop=0,
        lossless=True,
        method=6,
    )
    anmf = out_path.read_bytes().count(b"ANMF")
    anchor = [round(float(np.median(centers_x)), 1), round(float(np.median(bottoms)) + 1.0, 1)]
    print(f"Saved {out_path} ({out_path.stat().st_size // 1024} KB), ANMF={anmf}, green_fringe={green_fringe}, magenta={magenta_px}, anchor={anchor}")

    # Update character.json walk anchor cleanly.
    cj_path = PACK_DIR / "character.json"
    cj = json.loads(cj_path.read_text(encoding="utf-8"))
    cj["clips"]["walk"]["anchor"] = anchor
    cj_path.write_text(json.dumps(cj, indent=2) + "\n", encoding="utf-8")
    print(f"Updated {cj_path} walk anchor -> {anchor}")


if __name__ == "__main__":
    main()
