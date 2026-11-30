#!/usr/bin/env python3
"""Takes Munchlax off the black background of its picture.

    python3 cut_out.py original.jpg cutout.png

The picture is a render on black, so no model is needed. Three things are done:

- The black is found by filling in from the border of the picture through everything dark.
  Dark places inside the figure (the crease under its chin, between its toes) are not
  reached and stay.
- On the floor round its feet the picture has a ring of grey light. It is grey, and the
  figure is nowhere grey (its fur is blue and its feet are cream), so near the floor the
  fill also runs through anything dim with no colour in it.
- Along the edge, a pixel is partly figure and partly black. On black, the picture is
  the figure's colour times how much of the pixel it covers, so the cover is how bright the
  pixel is against the fur just inside it, and dividing by it gives the colour back. That
  keeps the fuzz of the fur and leaves no dark rim on a light desktop.

Needs numpy, pillow and opencv-python-headless.
"""
import sys

import cv2
import numpy as np
from PIL import Image

DARK = 9            # at most this bright (of 255) counts as the black background
GLOW_TOP = 800      # the ring of light on the floor is below this row
GLOW_MAX = 40       # and is never brighter than this
GLOW_GREY = 7       # nor further from grey than this
EDGE = 4            # how far in from the black a pixel can be part see-through


def cut_out(src, dst):
    rgb = np.asarray(Image.open(src).convert("RGB"), np.float32)
    h, w = rgb.shape[:2]
    value = rgb.max(axis=2)
    chroma = value - rgb.min(axis=2)

    # What the fill may run through: black anywhere, and the grey glow near the floor.
    rows = np.arange(h)[:, None]
    passable = (value <= DARK) | ((rows >= GLOW_TOP) & (value <= GLOW_MAX) & (chroma <= GLOW_GREY))
    n, labels = cv2.connectedComponents(passable.astype(np.uint8), connectivity=4)
    border = np.unique(np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]]))
    background = np.isin(labels, border[border > 0]) & passable

    # The glow under the fuzz at the edge of the figure, guessed from the glow beside it.
    glow_seen = background & (rows >= GLOW_TOP)
    wsum = cv2.GaussianBlur(glow_seen.astype(np.float32), (0, 0), 6)
    glow = cv2.GaussianBlur(np.where(glow_seen, value, 0).astype(np.float32), (0, 0), 6) / np.maximum(wsum, 1e-3)
    glow = np.where(wsum > 0.02, glow, 0.0)

    figure = ~background
    # Specks of noise left in the black are not figure.
    n, labels, stats, _ = cv2.connectedComponentsWithStats(figure.astype(np.uint8), connectivity=8)
    figure = labels == (1 + np.argmax(stats[1:, cv2.CC_STAT_AREA]))

    # How bright the figure is just inside each edge pixel: the brightest thing within a
    # few pixels, smoothed. A pixel as bright as that is all figure.
    inside = np.where(figure, value, 0).astype(np.float32)
    near = cv2.GaussianBlur(cv2.dilate(inside, np.ones((2 * EDGE + 1,) * 2, np.uint8)), (0, 0), 1.5)
    depth = cv2.distanceTransform(figure.astype(np.uint8), cv2.DIST_L2, 5)
    cover = np.clip((value - glow) / np.maximum(0.86 * near - glow, 12), 0, 1)
    alpha = np.where(figure, np.where(depth <= EDGE, cover, 1.0), 0.0).astype(np.float32)
    # A hair's width of softening, so the fill's stair-stepped edge does not show.
    soft = cv2.GaussianBlur(alpha, (0, 0), 0.6)
    alpha = np.where(depth <= EDGE + 1, np.minimum(alpha, soft * 1.15), alpha).clip(0, 1)
    alpha[alpha < 0.03] = 0

    # The colour: the picture with the black taken out of it (and the glow, where there is
    # some). Where very little of a pixel is figure that is mostly noise, so those take the
    # colour of the fur beside them.
    a3 = alpha[..., None]
    lifted = np.clip((rgb - glow[..., None] * (1 - a3)) / np.maximum(a3, 0.3), 0, 255)
    solid = (alpha > 0.97).astype(np.float32)
    spread_w = cv2.GaussianBlur(solid, (0, 0), 2.5)
    spread = cv2.GaussianBlur(rgb * solid[..., None], (0, 0), 2.5) / np.maximum(spread_w, 1e-3)[..., None]
    trust = np.clip((alpha - 0.3) / 0.5, 0, 1)[..., None] * (spread_w > 0.02)[..., None] + (spread_w <= 0.02)[..., None]
    colour = lifted * trust + spread * (1 - trust)

    out = np.dstack([colour, alpha * 255]).clip(0, 255).astype(np.uint8)
    out[alpha == 0] = 0
    Image.fromarray(out, "RGBA").save(dst, optimize=True)
    ys, xs = np.nonzero(alpha > 0.5)
    print(f"{dst}: figure {xs.min()}..{xs.max()} x {ys.min()}..{ys.max()}")


if __name__ == "__main__":
    cut_out(*(sys.argv[1:3] if len(sys.argv) >= 3 else ("original.jpg", "cutout.png")))
