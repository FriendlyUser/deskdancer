#!/usr/bin/env python3
"""Build Alolan Vulpix's action_icy_breeze.webp from a 4x2 chroma-green sheet.

Usage:
    python3 build_icy_breeze.py <path-to-4x2-green-sheet.jpg|png> [out_dir]

Extracts Vulpix's opaque body with hue-safe green despill + outer faint-alpha edge
decontamination AND preserves translucent icy-cyan frost wisps/sparkles via green-screen
color unmixing (zero green halo on dark or light desktops). Normalises to match idle.webp
proportions on a 512x512 canvas with anchor [256, 495], native resolution (no upscaling;
reports recommended scale if native height differs from idle), and writes a lossless
one-shot animated WebP (loop=1).
"""

import os
import statistics
import struct
import sys
import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage

CENTRE_X = 256
FLOOR_TARGET = 488  # matches idle.webp (anchor [256, 495])
IDLE_BODY_H = 266.0  # canonical idle.webp standing height on 512x512 canvas
# 10 frames: wind-up (0-3), sustained gust flutter (4-7: f4, f5, f4, f5), cool-down (8-9)
# Trigger frame 4 fires at 500ms (or frame 5 at 660ms), total ~1520ms.
FRAME_ORDER = [0, 1, 2, 3, 4, 5, 4, 5, 6, 7]
DURATIONS = [90, 140, 130, 140, 160, 160, 150, 160, 170, 120]  # 1420ms total


def find_row_cuts(arr, y0, y1):
    w = arr.shape[1]
    is_bg = (arr[y0:y1, :, 1] > arr[y0:y1, :, 0] + 40) & (arr[y0:y1, :, 1] > arr[y0:y1, :, 2] + 40) & (arr[y0:y1, :, 1] > 140)
    fg_col = (~is_bg).sum(axis=0)
    cuts = [0]
    for frac in (0.25, 0.50, 0.75):
        cx = int(w * frac)
        lo, hi = max(0, cx - 55), min(w, cx + 56)
        best = lo + int(np.argmin(fg_col[lo:hi]))
        cuts.append(best)
    cuts.append(w)
    return cuts


def cutout_green_with_frost(rgb):
    im = rgb.astype(np.float32)
    r, g, b = im[:, :, 0], im[:, :, 1], im[:, :, 2]

    # 1. Opaque body mask via chroma-green flood from borders (same proven Vulpix pipeline)
    bg_like = (g > r + 22) & (g > b + 18) & (g > 75)
    lab, _ = ndimage.label(bg_like)
    border = set(np.unique(np.concatenate([lab[0, :], lab[-1, :], lab[:, 0], lab[:, -1]]))) - {0}
    fg = ~np.isin(lab, list(border))

    flab, fn = ndimage.label(fg)
    sizes = ndimage.sum(fg, flab, range(1, fn + 1))
    largest = int(np.argmax(sizes)) + 1
    body = flab == largest
    body = ndimage.binary_fill_holes(body)
    body = body & ~((g > r + 25) & (g > b + 20) & (g > 85))

    # Crisp body alpha
    eroded = ndimage.binary_erosion(body, iterations=1)
    rim1 = eroded & ~ndimage.binary_erosion(eroded, iterations=1)
    eroded[rim1 & (g > r + 12) & (g > b + 10)] = False

    body_alpha = np.asarray(
        Image.fromarray((eroded.astype(np.uint8) * 255)).filter(ImageFilter.GaussianBlur(0.6))
    ).astype(np.float32)
    inner = ndimage.binary_erosion(eroded, iterations=1)
    body_alpha[inner] = 255.0
    body_alpha[~body] = 0.0

    out = np.dstack([rgb, np.clip(np.round(body_alpha), 0, 255).astype(np.uint8)])

    # Hue-safe green despill on body (preserves icy cyan paws where B >= G)
    rr = out[:, :, 0].astype(np.float32)
    gg = out[:, :, 1].astype(np.float32)
    bb = out[:, :, 2].astype(np.float32)
    aa = out[:, :, 3].astype(np.float32)

    max_rb = np.maximum(rr, bb)
    spill = np.maximum(0.0, gg - max_rb)
    rim = ndimage.binary_dilation(aa < 245, iterations=4)
    mask_sp = (aa > 0) & ((rim & (spill > 0)) | (spill > 8))
    gg[mask_sp] = max_rb[mask_sp]
    out[:, :, 1] = np.clip(np.round(gg), 0, 255).astype(np.uint8)

    # Outer edge decontamination for body outline
    src_mask = out[:, :, 3] >= 180
    outer = (out[:, :, 3] >= 1) & (out[:, :, 3] < 160)
    if outer.any() and src_mask.any():
        dist, inds = ndimage.distance_transform_edt(~src_mask, return_indices=True)
        pull = outer & (dist <= 3.0)
        if pull.any():
            out[pull, 0] = out[inds[0, pull], inds[1, pull], 0]
            out[pull, 1] = out[inds[0, pull], inds[1, pull], 1]
            out[pull, 2] = out[inds[0, pull], inds[1, pull], 2]

    # 2. Translucent icy frost wisps & sparkles (outside body, right of body centre)
    # Against pure #00FF00 green backdrop, a pale cyan-white mist pixel C = a*F + (1-a)*(0,255,0)
    # has R = a*Fr and B = a*Fb, so max(R, B) directly measures frost opacity!
    ys_b, xs_b = np.where(body)
    body_cx = (xs_b.min() + xs_b.max()) / 2.0
    body_top, body_bot = ys_b.min(), ys_b.max()

    X = np.broadcast_to(np.arange(rgb.shape[1])[None, :], rgb.shape[:2])
    Y = np.broadcast_to(np.arange(rgb.shape[0])[:, None], rgb.shape[:2])

    # Search zone: to the right of body midpoint, within vertical body span (with small margin)
    in_cone = (X >= body_cx + 15) & (Y >= max(0, body_top - 10)) & (Y <= min(rgb.shape[0] - 1, body_bot))
    not_body = ~ndimage.binary_dilation(body, iterations=2)
    # Frost pixels have noticeably elevated R and B compared to pure #00FF00 background (where R~0..15, B~0..15)
    frost_signal = np.maximum(r, b)
    # Subtract JPEG green-screen floor (~22) and scale softly
    frost_a = np.clip((frost_signal - 26.0) / 190.0, 0.0, 1.0)
    # Keep only coherent mist/sparkle regions (drop tiny 1px JPEG compression dust)
    frost_mask = in_cone & not_body & (frost_a > 0.05) & (b >= r - 20)
    frost_mask = ndimage.binary_opening(frost_mask, iterations=1) | (in_cone & not_body & (frost_a > 0.25))
    # Smooth frost alpha slightly so wisps stay silky
    frost_a = np.where(frost_mask, frost_a, 0.0)
    frost_a = np.asarray(
        Image.fromarray(np.clip(np.round(frost_a * 255), 0, 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(0.5))
    ).astype(np.float32) / 255.0
    frost_a = np.where(not_body & in_cone & (frost_a > 0.03), frost_a, 0.0)
    # Feather the rightmost 20px of the cell so peak frost ribbons taper naturally without a flat edge
    edge_fade = np.clip((rgb.shape[1] - 1 - X) / 20.0, 0.0, 1.0)
    frost_a = frost_a * edge_fade

    # Blend frost color: brighter cores -> snowy white (248, 253, 255), outer mist -> icy cyan (175, 238, 255)
    core = np.clip((frost_a - 0.35) / 0.55, 0.0, 1.0)
    fr_r = 175.0 + (248.0 - 175.0) * core
    fr_g = 238.0 + (253.0 - 238.0) * core
    fr_b = 255.0

    apply_frost = frost_a > 0.03
    if apply_frost.any():
        out[apply_frost, 0] = np.clip(np.round(fr_r[apply_frost]), 0, 255).astype(np.uint8)
        out[apply_frost, 1] = np.clip(np.round(fr_g[apply_frost]), 0, 255).astype(np.uint8)
        out[apply_frost, 2] = 255
        out[apply_frost, 3] = np.clip(np.round(frost_a[apply_frost] * 255.0), 0, 255).astype(np.uint8)

    out[out[:, :, 3] == 0, :3] = 0
    return out, (int(xs_b.min()), int(ys_b.min()), int(xs_b.max()), int(ys_b.max()))


def parse_anmf(path):
    data = open(path, "rb").read()
    p = 12
    durs = []
    loop = None
    while p < len(data) - 8:
        fourcc = data[p : p + 4]
        sz = struct.unpack("<I", data[p + 4 : p + 8])[0]
        body = data[p + 8 : p + 8 + sz]
        if fourcc == b"ANIM":
            loop = struct.unpack("<H", body[4:6])[0]
        elif fourcc == b"ANMF":
            durs.append(body[12] | (body[13] << 8) | (body[14] << 16))
        p += 8 + sz + (sz & 1)
    return durs, loop


def main():
    if len(sys.argv) < 2:
        sys.exit("Usage: build_icy_breeze.py <sheet_path> [out_dir] [preview_path]")
    sheet_path = sys.argv[1]
    out_dir = sys.argv[2] if len(sys.argv) > 2 else os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    preview_path = sys.argv[3] if len(sys.argv) > 3 else None

    sh = Image.open(sheet_path).convert("RGB")
    arr = np.asarray(sh, dtype=np.float32)
    w, h = sh.size
    mid_y = h // 2

    raw_frames = []
    body_boxes = []
    for r in range(2):
        y0, y1 = (0, mid_y) if r == 0 else (mid_y, h)
        cuts = find_row_cuts(arr, y0, y1)
        for c in range(4):
            cell = np.asarray(sh.crop((cuts[c], y0, cuts[c + 1], y1)))
            rgba, bbox = cutout_green_with_frost(cell)
            raw_frames.append(rgba)
            body_boxes.append(bbox)

    # Check native standing body height (frames 0 and 7) vs idle.webp (266px)
    stand_h = statistics.mean([body_boxes[0][3] - body_boxes[0][1] + 1, body_boxes[7][3] - body_boxes[7][1] + 1])
    scale_ratio = IDLE_BODY_H / stand_h
    print(f"Native standing height: {stand_h:.1f}px (idle={IDLE_BODY_H:.0f}px) -> recommended character.json scale={scale_ratio:.3f}")

    # Align each frame cleanly by its own grounded paw line (body bottom -> FLOOR_TARGET)
    # and anchor Vulpix's body centre horizontally at CENTRE_X (so frost wisps extend rightward
    # without pulling the body left!). Keep integer shifts, no upscaling.
    canvas_8 = []
    for i, (fr, bbox) in enumerate(zip(raw_frames, body_boxes)):
        bx0, by0, bx1, by1 = bbox
        body_cx = (bx0 + bx1) / 2.0
        # Slight horizontal shift left (-28px) across all frames leaves generous room for frost wisps on the right
        dx = int(round(CENTRE_X - body_cx))
        dy = int(round(FLOOR_TARGET - by1))

        # Check right overflow of frost wisps
        ys_a, xs_a = np.where(fr[:, :, 3] > 20)
        min_x, max_x = int(xs_a.min()) + dx, int(xs_a.max()) + dx
        min_y, max_y = int(ys_a.min()) + dy, int(ys_a.max()) + dy
        if max_x >= 510:
            print(f"  f{i}: frost reaches x={max_x} (body_cx_shift={dx})")
        cnv = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
        cnv.alpha_composite(Image.fromarray(fr, "RGBA"), (dx, dy))
        canvas_8.append(cnv)

    seq = [canvas_8[idx] for idx in FRAME_ORDER]
    out_path = os.path.join(out_dir, "action_icy_breeze.webp")
    seq[0].save(
        out_path,
        format="WEBP",
        save_all=True,
        append_images=seq[1:],
        duration=DURATIONS,
        loop=1,  # one-shot action!
        lossless=True,
        method=6,
    )

    durs, loop = parse_anmf(out_path)
    print(f"Wrote {out_path}: {len(durs)} frames, total={sum(durs)}ms, loop={loop}, size={os.path.getsize(out_path)}B")

    if preview_path:
        # Contact sheet: top 2 rows on dark bg, bottom 2 rows on light bg (all 8 unique poses)
        cell_sz = 256
        sheet = Image.new("RGB", (cell_sz * 4, cell_sz * 4), (30, 34, 52))
        for bg_idx, bg in enumerate([(30, 34, 52), (235, 240, 248)]):
            for idx, fr in enumerate(canvas_8):
                r = bg_idx * 2 + idx // 4
                c = idx % 4
                tile = Image.new("RGBA", (512, 512), (*bg, 255))
                tile.alpha_composite(fr)
                sheet.paste(tile.convert("RGB").resize((cell_sz, cell_sz), Image.LANCZOS), (c * cell_sz, r * cell_sz))
        sheet.save(preview_path)
        print(f"Saved preview: {preview_path}")


if __name__ == "__main__":
    main()
