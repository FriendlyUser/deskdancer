#!/usr/bin/env python3
"""Cuts Frankie out of the drawing and saves him on a transparent background.

    python3 cut_out.py original.jpg cutout.png

The drawing sits on plain white with a soft grey shadow on the floor under his boots, so
no model is needed. The white is flood-filled in from the edges of the picture; below his
ankles the fill also runs through anything pale and grey, which takes the shadow with it.
Everything in the drawing has a dark outline round it, so the fill never gets inside.

Each pixel along the edge is then split into "how much of it is drawing" and "what colour
the drawing is", by measuring how far it sits from the background next to it (white, or
the shadow) towards the colour of the solid line art next to it. That keeps the smooth
edges without leaving a pale fringe on a dark desktop.

cutout.png keeps the size and the coordinates of the original, which is what
make_frames.py works from. Needs numpy, pillow and opencv-python-headless.
"""
import sys

import cv2
import numpy as np
from PIL import Image

WHITE_MIN = 236                 # a pixel is background-white if all channels reach this
SHADOW_TOP = 770                # the floor shadow is only looked for below this row
SHADOW_MIN, SHADOW_GREY = 158, 30   # shadow: every channel at least this, and nearly grey
EDGE = 2.5                      # how far, in pixels, the soft edge reaches each way


def main(src, dst):
    rgb = np.asarray(Image.open(src).convert("RGB"), np.float32) / 255
    h, w, _ = rgb.shape
    lo, hi = rgb.min(axis=2), rgb.max(axis=2)

    # Background: near-white anywhere, pale grey down by the floor, reached from the border.
    pale = lo >= WHITE_MIN / 255
    shadow = (lo >= SHADOW_MIN / 255) & (hi - lo <= SHADOW_GREY / 255)
    shadow[:SHADOW_TOP] = False
    open_ = (pale | shadow).astype(np.uint8)
    _, labels = cv2.connectedComponents(open_, connectivity=4)
    border = np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]])
    bg = np.isin(labels, list(set(np.unique(border)) - {0}))

    # Only the character himself stays: specks of shadow the fill went round are dropped.
    count, lab, stats, _ = cv2.connectedComponentsWithStats((~bg).astype(np.uint8), connectivity=8)
    biggest = 1 + int(np.argmax(stats[1:, cv2.CC_STAT_AREA]))
    bg = lab != biggest

    # Edge pixels: how far each is from the background beside it, towards the colour of
    # the solid art beside it.
    dist_in = cv2.distanceTransform((~bg).astype(np.uint8), cv2.DIST_L2, 5)
    dist_out = cv2.distanceTransform(bg.astype(np.uint8), cv2.DIST_L2, 5)
    solid = (dist_in > EDGE).astype(np.float32)
    clear = (dist_out > EDGE).astype(np.float32)

    def nearby(mask, sigma):
        weight = cv2.GaussianBlur(mask, (0, 0), sigma) + 1e-6
        return cv2.GaussianBlur(rgb * mask[..., None], (0, 0), sigma) / weight[..., None]

    art = nearby(solid, 2.0)
    back = nearby(clear, 3.0)
    toward = back - art
    away = back - rgb
    norm = (toward * toward).sum(axis=2)
    alpha = np.where(norm > 0.05, (away * toward).sum(axis=2) / np.maximum(norm, 1e-6), 1)
    alpha = np.clip((np.clip(alpha, 0, 1) - 0.06) / 0.9, 0, 1)
    alpha = np.where(solid > 0, 1, alpha)
    alpha = np.where(clear > 0, 0, alpha)

    # Colour of edge pixels: what is left after taking the background back out, trusting
    # it less (and the nearby art more) the fainter the pixel is.
    a3 = alpha[..., None]
    unmixed = (rgb - back * (1 - a3)) / np.maximum(a3, 1e-3)
    t = np.clip((alpha - 0.35) / 0.5, 0, 1)[..., None]
    colour = np.clip(art + (unmixed - art) * t, 0, 1)
    colour = np.where(solid[..., None] > 0, rgb, colour)

    out = np.dstack([colour, alpha])
    out[alpha <= 0] = 0
    ys, xs = np.nonzero(alpha > 0.5)
    Image.fromarray((out * 255 + 0.5).astype(np.uint8), "RGBA").save(dst, optimize=True)
    print(f"saved {dst} ({w}x{h}); he spans x {xs.min()}..{xs.max()}, y {ys.min()}..{ys.max()}")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(*sys.argv[1:])
