#!/usr/bin/env python3
"""Build Spring Deerling's scruff-dangling drag.webp from a 4x2 chroma-green sheet.

Usage:
    python3 build_drag.py <path-to-4x2-green-sheet.jpg|png> [out_dir]

Cuts the 4x2 grid at native 1:1 resolution (character.json carries scale: 1.18 so
DeskDancer downscales directly from native pixels to match idle head proportions),
strips the chroma-green backdrop with green despill and outer faint-alpha edge
decontamination, places all 8 poses with a single transform centred on x=256 and
dangling hooves hovering cleanly above anchor [256, 492], and encodes a lossless
animated WebP loop.
"""

import os
import statistics
import struct
import sys
import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
PACK_DIR = os.path.dirname(SCRIPT_DIR)

CENTRE_X = 256
FLOOR_TARGET = 489  # anchor is [256, 492]
DURATIONS = [90, 85, 90, 80, 90, 90, 85, 90]  # 700ms lively scruff-kick loop


def cutout_green(rgb):
    im = rgb.astype(np.float32)
    r, g, b = im[:, :, 0], im[:, :, 1], im[:, :, 2]

    bg_like = (g > r + 22) & (g > b + 18) & (g > 75)
    lab, _ = ndimage.label(bg_like)
    border = set(np.unique(np.concatenate([lab[0, :], lab[-1, :], lab[:, 0], lab[:, -1]]))) - {0}
    fg = ~np.isin(lab, list(border))

    flab, fn = ndimage.label(fg)
    sizes = ndimage.sum(fg, flab, range(1, fn + 1))
    largest = int(np.argmax(sizes)) + 1
    fg2 = flab == largest
    fg2 = ndimage.binary_fill_holes(fg2)
    fg2 = fg2 & ~((g > r + 25) & (g > b + 20) & (g > 85))

    eroded = ndimage.binary_erosion(fg2, iterations=1)
    rim1 = eroded & ~ndimage.binary_erosion(eroded, iterations=1)
    eroded[rim1 & (g > r + 12) & (g > b + 10)] = False

    alpha = np.asarray(
        Image.fromarray((eroded.astype(np.uint8) * 255)).filter(ImageFilter.GaussianBlur(0.65))
    ).astype(np.float32)
    inner = ndimage.binary_erosion(eroded, iterations=1)
    alpha[inner] = 255.0
    alpha[~fg2] = 0.0

    out = np.dstack([rgb, np.clip(np.round(alpha), 0, 255).astype(np.uint8)])

    # Green despill around rim and any residual green-dominant pixels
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

    # Pull faint outer anti-aliased fringe (1 <= a < 160) RGB from nearest outline pixel (a >= 180)
    src_mask = out[:, :, 3] >= 180
    outer = (out[:, :, 3] >= 1) & (out[:, :, 3] < 160)
    if outer.any() and src_mask.any():
        dist, inds = ndimage.distance_transform_edt(~src_mask, return_indices=True)
        pull = outer & (dist <= 3.0)
        if pull.any():
            out[pull, 0] = out[inds[0, pull], inds[1, pull], 0]
            out[pull, 1] = out[inds[0, pull], inds[1, pull], 1]
            out[pull, 2] = out[inds[0, pull], inds[1, pull], 2]

    out[out[:, :, 3] == 0, :3] = 0
    return out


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
        sys.exit("Usage: build_drag.py <sheet_path> [out_dir]")
    sheet_path = sys.argv[1]
    out_dir = sys.argv[2] if len(sys.argv) > 2 else PACK_DIR

    sh = Image.open(sheet_path).convert("RGB")
    w, h = sh.size
    cw, ch = w // 4, h // 2
    frames = []
    bboxes = []
    for r in range(2):
        for c in range(4):
            cell = np.asarray(sh.crop((c * cw, r * ch, (c + 1) * cw, (r + 1) * ch)))
            rgba = cutout_green(cell)
            ys, xs = np.where(rgba[:, :, 3] > 128)
            bboxes.append((int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max())))
            frames.append(rgba)

    med_cx = statistics.median((b[0] + b[2]) / 2.0 for b in bboxes)
    ref_bot = max(b[3] for b in bboxes)
    dx = int(round(CENTRE_X - med_cx))
    dy = int(round(FLOOR_TARGET - ref_bot))

    canvas_frames = []
    for i, fr in enumerate(frames):
        cnv = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
        cnv.alpha_composite(Image.fromarray(fr, "RGBA"), (dx, dy))
        canvas_frames.append(cnv)

    out_path = os.path.join(out_dir, "drag.webp")
    canvas_frames[0].save(
        out_path,
        format="WEBP",
        save_all=True,
        append_images=canvas_frames[1:],
        duration=DURATIONS,
        loop=0,
        lossless=True,
        method=6,
    )

    durs, loop = parse_anmf(out_path)
    clipped = []
    gspill_total = 0
    for i, im in enumerate(canvas_frames):
        arr = np.asarray(im)
        a = arr[:, :, 3]
        bb = im.getchannel("A").getbbox()
        if bb[0] <= 2 or bb[1] <= 2 or bb[2] >= 510 or bb[3] >= 510:
            clipped.append((i, bb))
        rr, gg, bb_c = arr[:, :, 0].astype(int), arr[:, :, 1].astype(int), arr[:, :, 2].astype(int)
        gspill_total += int(((a > 10) & (gg > rr + 15) & (gg > bb_c + 12) & (gg > 60)).sum())
    print(
        f"deerling/drag.webp: {len(durs)}f total={sum(durs)}ms loop={loop} "
        f"offset=({dx},{dy}) size={os.path.getsize(out_path)/1024:.1f}KB "
        f"clipped={clipped} gspill={gspill_total}"
    )


if __name__ == "__main__":
    main()
