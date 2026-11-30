#!/usr/bin/env python3
"""Builds Munchlax's animations from one cut-out picture.

    python3 make_frames.py                # writes the clips and character.json into the pack
    python3 make_frames.py --sheet        # also saves sheet.png, frames of every clip on one page
    python3 make_frames.py idle drag      # only rebuilds the clips named
    python3 make_frames.py --parts        # saves parts.png: the puppet's pieces pulled apart
    python3 make_frames.py --check        # is it, standing still, the picture? (numbers)
    python3 make_frames.py --showcase     # draws docs/munchlax.png, its picture in the README

It takes a few minutes for everything.

The picture is treated as a puppet with these working parts:

- Head. Everything above the bottom of its cream jaw is one layer that tips and nods on
  its neck. Under it the top of the body is painted in.
- Mouth. The picture's mouth is shut: the line where blue fur meets the cream jaw. To open
  it the fur above the line is pushed up and the jaw below it is pressed down, most in the
  middle and not at all at the corners, and the inside of the mouth, with a tongue, is
  painted in between. Its two teeth stand on the jaw and go down with it.
- Eyes. Each eye is lifted off and the fur carried on under it. The pupil is taken off the
  white, so it can look about, and grow or shrink; and lids of fur close over the white
  from above (a blink, a sleepy look) or from below (a smile).
- Ears. They bend from where they join the head, each on its own.
- Arms. Each turns about its shoulder and can swing across its front. The body they hid
  is painted in.
- Feet. Each is a layer behind the ragged hem of its fur and is carried on upwards out of
  sight, so it can be picked up, tipped and put down. Sitting, it shows the soles of its
  feet, which are painted from shapes.
- Body. Lean, squash and hops about the point between the feet; its belly can be pushed
  in and bounce back, and the hem of its fur swings.
- Things. An apple that gets eaten, stars, sparks, dust and a bubble, painted from shapes.

Every clip is drawn on the same canvas with the feet in the same place, then trimmed to
the part it uses; character.json records where the feet are in each clip (anchor), so
clips never jump. Coordinates are pixels of cutout.png, which are those of original.jpg.
Needs numpy, pillow and opencv-python-headless. This folder starts with "_", so the app
does not load anything from it.
"""
import json
import math
import multiprocessing
import random
import sys
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
PACK = HERE.parent

X0, Y0, X1, Y1 = -210, -330, 970, 960       # canvas, in cutout pixels: room for arms out, hops and things in the air
W, H = X1 - X0, Y1 - Y0
OUT = 0.48                                  # saved size, relative to cutout.png
SS = 3                                      # supersampling for painted shapes
HEIGHT = 150                                # how tall it stands on screen at 100%, in pixels

# ---- where things are, in cutout pixels

FEET_X = 366                                # the point between its feet
FLOOR = 913                                 # the row its feet stand on

# The head: everything above the bottom of the jaw. Its outer edge is drawn generously,
# through empty space; only the bottom matters, where it runs along the dark line between
# the jaw and the body.
HEAD = [(100, 438), (166, 442), (180, 476), (195, 497), (210, 511), (225, 523), (237, 528.5), (270, 528),
        (300, 527.5), (345, 526), (400, 525), (450, 525), (500, 525), (529, 527), (541, 522.5), (555, 510.5),
        (570, 491.5), (585, 467.5), (600, 442), (690, 438), (690, 20), (100, 20)]
NECK_PIVOT = (372, 520)                     # the head tips about this
HEAD_MID = (384, 370)                       # and squashes about this
# What shows of the body when the head lifts: its top, carried on up under the jaw.
NECK = [(222, 541), (236, 505), (266, 478), (505, 478), (532, 505), (542, 541)]
NECK_ROW = 529                              # the body just under this row is what is carried on upwards

# The mouth. The line of it is read off the picture (where cream begins under blue); this
# is the middle of the face, which it opens widest at, and how far it reaches each way.
MOUTH_MID = 342
MOUTH_HALF = (158, 236)
JAW_BOTTOM = 524                            # the jaw is pressed down towards this row
TEETH = [(262, 386, 305, 426), (366, 382, 410, 426)]       # boxes the two teeth are found in

# Eyes: boxes the whites are found in. Everything else about them is measured.
EYES = {"L": (240, 285, 318, 388), "R": (362, 281, 444, 380)}
EYE_RIM = 7                                 # the dark rim round each eye goes with it, this many pixels wide

# Ears bend above this row, and the notch between them is at this column.
EAR_ROOT = 268
EAR_NOTCH = 383
EAR_LENGTH = 190

# The arm on our left. ARM_L_CUT runs from the top of the shoulder down the crease between
# arm and body to the armpit; ARM_L_OUT carries on round the outside, through empty space.
ARM_L_CUT = [(208, 544), (204, 556), (203, 566), (196, 590), (186, 612), (176, 632), (166, 652), (157, 672),
             (150, 690), (146, 704)]
ARM_L_OUT = [(140, 716), (120, 740), (80, 780), (0, 790), (0, 560), (150, 520), (200, 528)]
SHOULDER_L = (180, 626)
# The arm on our right, nearer to us: its crease starts further in, and above it the cut
# goes through plain fur up to where the shoulder meets the jaw.
ARM_R_CUT = [(532, 527), (523, 544), (520, 560), (524, 575), (528, 590), (533, 610), (540, 630), (549, 650),
             (560, 668), (575, 685), (592, 700), (607, 713)]
ARM_R_OUT = [(614, 722), (640, 750), (680, 790), (765, 790), (765, 560), (600, 500), (545, 510)]
SHOULDER_R = (550, 628)
ARM_TIP = {"L": (48, 742), "R": (708, 742)}
# Each cut carried on at both ends, up under the jaw and down the side of the body: how far
# the arm's shadow reaches, which is painted out of the body with the arm.
CUT_ON = {"L": ([(213, 518)], [(140, 718), (135, 734)]), "R": ([(538, 510)], [(615, 724), (620, 739)])}
# The side of the body under each arm, which the picture does not show: from under the jaw
# down to where its side comes out from under the arm.
BODY_SIDE = {"L": [(238, 527), (222, 538), (207, 553), (196, 574), (186, 598), (175, 623), (164, 648), (153, 672),
                   (144, 694), (137, 712), (133, 728), (129, 746), (124, 766), (120, 790)],
             "R": [(531, 527), (540, 541), (545, 558), (549, 578), (554, 600), (561, 623), (570, 646), (581, 667),
                   (594, 687), (606, 704), (615, 720), (623, 738), (630, 757), (637, 780)]}
BODY_INSIDE = {"L": [(330, 800), (330, 520)], "R": [(450, 800), (450, 520)]}
SHOULDER = {"L": SHOULDER_L, "R": SHOULDER_R}

# Feet. Each is found by its colour under the hem; these are the whole of each foot and
# the leg above it, most of which the fur hides.
FOOT = {"L": [(130, 921), (131, 894), (150, 879), (160, 862), (171, 841), (190, 829), (215, 822), (262, 822),
              (305, 834), (332, 852), (345, 874), (347, 897), (341, 921)],
        "R": [(398, 921), (400, 895), (403, 872), (414, 850), (442, 832), (492, 822), (544, 828), (574, 846),
              (589, 868), (596, 892), (598, 921)]}
ANKLE = {"L": (232, 868), "R": (498, 870)}
FEET_TOP = 836                              # nothing above this row is foot

BELLY = (346, 600)                          # the middle of the cream patch on its belly
HEM_ROW = 770                               # the fur below this row swings

# Colours for what is painted in. The rest come from the picture.
MOUTH_DEEP = (0.23, 0.035, 0.06)
MOUTH_RED = (0.60, 0.13, 0.15)
TONGUE = (0.95, 0.52, 0.55)
LID_LINE = (0.015, 0.05, 0.11)
STAR = (1.0, 0.93, 0.45)
STAR_EDGE = (1.0, 0.62, 0.10)


# ---------------------------------------------------------------- helpers

def to_canvas(x, y):
    return x - X0, y - Y0


def poly_mask(points, feather=0.0):
    m = np.zeros((H, W), np.uint8)
    pts = np.array([to_canvas(*p) for p in points]) * 16
    cv2.fillPoly(m, [np.round(pts).astype(np.int32)], 255, cv2.LINE_AA, shift=4)
    m = m.astype(np.float32) / 255
    return cv2.GaussianBlur(m, (0, 0), feather) if feather else m


def coverage(draw, size=None):
    """Runs draw(canvas, px) on a supersampled canvas and returns the smoothed coverage.
    px maps canvas pixels to fixed-point supersampled pixels."""
    w, h = size or (W, H)
    c = np.zeros((h * SS, w * SS), np.uint8)
    draw(c, lambda x, y: (int(round(x * SS * 16)), int(round(y * SS * 16))))
    return cv2.resize(c, (w, h), interpolation=cv2.INTER_AREA).astype(np.float32) / 255


def catmull(pts, wd):
    if len(pts) < 3:
        t = np.linspace(0, 1, 48)[:, None]
        return pts[0] + (pts[1] - pts[0]) * t, wd[0] + (wd[1] - wd[0]) * t[:, 0]
    p = np.vstack([2 * pts[0] - pts[1], pts, 2 * pts[-1] - pts[-2]])
    out, ow = [], []
    for i in range(1, len(p) - 2):
        seg = np.hypot(*(p[i + 1] - p[i]))
        n = max(4, int(seg * 2))
        for t in np.linspace(0, 1, n, endpoint=False):
            t2, t3 = t * t, t * t * t
            out.append(0.5 * ((2 * p[i]) + (-p[i - 1] + p[i + 1]) * t
                              + (2 * p[i - 1] - 5 * p[i] + 4 * p[i + 1] - p[i + 2]) * t2
                              + (-p[i - 1] + 3 * p[i] - 3 * p[i + 1] + p[i + 2]) * t3))
            ow.append(wd[i - 1] + (wd[i] - wd[i - 1]) * t)
    out.append(p[-2])
    ow.append(wd[-1])
    return np.array(out), np.array(ow)


def stroke(points, widths, size=None):
    """A tapering line through the points (canvas pixels), as coverage."""
    pts = np.array(points, np.float64)
    wd = np.broadcast_to(np.array(widths, np.float64), (len(pts),)).copy()
    dense, dw = catmull(pts, wd)

    def draw(c, px):
        for (x, y), r in zip(dense, dw / 2):
            cv2.circle(c, px(x, y), max(1, int(round(r * SS * 16))), 255, -1, cv2.LINE_8, shift=4)
    return coverage(draw, size)


def shape(points, smooth=True, size=None):
    """Filled closed shape through the points (canvas pixels), as coverage."""
    points = np.array(points, np.float64)
    dense = catmull(np.vstack([points, points[:1]]), np.ones(len(points) + 1))[0] if smooth else points

    def draw(c, px):
        cv2.fillPoly(c, [np.array([px(x, y) for x, y in dense], np.int32)], 255, cv2.LINE_8, shift=4)
    return coverage(draw, size)


def paint(img, cov, colour):
    """Paints an opaque colour over a premultiplied image with the given coverage."""
    m = cov[..., None]
    out = img * (1 - m)
    out[..., :3] += np.asarray(colour, np.float32) * m
    out[..., 3:] += m
    return out


def over(top, under):
    return top + under * (1 - top[..., 3:])


def membrane_fill(img, hole, valid, steps=500):
    """Fills `hole` with colours that blend smoothly between the `valid` pixels round its
    edge (every filled pixel becomes the average of its usable neighbours). Pixels that
    are neither are left out, so what is next to the hole does not bleed into it."""
    ys, xs = np.nonzero(hole)
    y0, y1, x0, x1 = max(0, ys.min() - 16), ys.max() + 17, max(0, xs.min() - 16), xs.max() + 17
    sub = img[y0:y1, x0:x1, :3].copy()
    h = hole[y0:y1, x0:x1]
    use = (valid[y0:y1, x0:x1] & ~h).astype(np.float32)
    live = np.maximum(use, h.astype(np.float32))
    guess = None
    for sigma in (32, 16, 8, 4):
        wv = cv2.GaussianBlur(use, (0, 0), sigma)
        gv = cv2.GaussianBlur(sub * use[..., None], (0, 0), sigma) / (wv[..., None] + 1e-6)
        if guess is None:
            guess = gv
        else:
            conf = np.clip(wv / 0.2, 0, 1)[..., None]
            guess = guess * (1 - conf) + gv * conf
    fill = np.where(h[..., None], guess, sub)
    k = np.array([[0, 1, 0], [1, 0, 1], [0, 1, 0]], np.float32)
    weight = cv2.filter2D(live, -1, k, borderType=cv2.BORDER_CONSTANT) + 1e-6
    for _ in range(steps):
        avg = cv2.filter2D(fill * live[..., None], -1, k, borderType=cv2.BORDER_CONSTANT) / weight[..., None]
        fill = np.where(h[..., None], avg, sub)
    out = img.copy()
    out[y0:y1, x0:x1, :3] = np.where(h[..., None], fill, sub)
    out[..., 3] = np.maximum(out[..., 3], hole.astype(np.float32))
    return out


def transform(img, matrix, interp=cv2.INTER_LINEAR):
    return cv2.warpAffine(img, matrix, (W, H), flags=interp, borderValue=0)


def about(cx, cy, deg=0.0, sx=1.0, sy=None, dx=0.0, dy=0.0):
    """2x3 matrix: scale and rotate about (cx, cy) in canvas pixels, then move. A positive
    angle turns things clockwise on screen."""
    sy = sx if sy is None else sy
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    a = np.array([[c * sx, -s * sy], [s * sx, c * sy]])
    t = np.array([cx, cy]) - a @ np.array([cx, cy]) + np.array([dx, dy])
    return np.hstack([a, t[:, None]]).astype(np.float64)


def compose(*ms):
    """The 2x3 matrix that applies the last one given first: compose(c, b, a) is a, then
    b, then c."""
    out = np.eye(3)
    for m in ms:
        out = out @ np.vstack([m, [0, 0, 1]])
    return out[:2]


IDENTITY = np.array([[1.0, 0, 0], [0, 1.0, 0]])


def moved(m):
    return not np.allclose(m, IDENTITY, atol=1e-9)


def placed(layer, m):
    return transform(layer, m) if moved(m) else layer


def unpremultiply(img):
    a = img[..., 3:]
    rgb = np.where(a > 1e-4, img[..., :3] / np.maximum(a, 1e-4), 0)
    return np.dstack([np.clip(rgb, 0, 1), np.clip(a, 0, 1)])


def smoothstep(t):
    t = np.clip(t, 0, 1)
    return t * t * (3 - 2 * t)


def offset_line(points, by):
    """The points moved sideways by `by` pixels: to the left of the way the line runs for a
    positive number."""
    p = np.array(points, np.float64)
    d = np.gradient(p, axis=0)
    d /= np.maximum(np.hypot(d[:, 0], d[:, 1]), 1e-6)[:, None]
    return [tuple(v) for v in p + np.stack([d[:, 1], -d[:, 0]], axis=1) * by]


def box_of(mask, pad=0):
    ys, xs = np.nonzero(mask)
    return max(0, ys.min() - pad), min(H, ys.max() + 1 + pad), max(0, xs.min() - pad), min(W, xs.max() + 1 + pad)


# ---------------------------------------------------------------- the picture, taken apart

class Fur:
    """The fine grain of the fur, to put on what is painted in: a filled-in patch is
    smooth, and takes its grain from fur a little way off."""

    def __init__(self, base):
        rgb = unpremultiply(base)
        solid = base[..., 3] > 0.99
        blue = (rgb[..., 2] > rgb[..., 0] + 0.08) & solid
        # Measured against the fur round each pixel, and only well inside the fur: next to
        # the cream of its belly or its outline, the difference is that edge, not grain.
        w = blue.astype(np.float32)
        smooth = cv2.GaussianBlur(rgb[..., :3] * w[..., None], (0, 0), 4) / np.maximum(cv2.GaussianBlur(w, (0, 0), 4), 1e-3)[..., None]
        inner = cv2.erode(blue.astype(np.uint8), np.ones((17, 17), np.uint8)) > 0
        self.grain = np.where(inner[..., None], rgb[..., :3] - smooth, 0).astype(np.float32)
        self.blue = blue

    def add(self, img, hole, shift, strength=1.0):
        """Adds to the pixels of `hole` the grain of the fur `shift` (dx, dy) away."""
        dx, dy = shift
        moved_grain = transform(self.grain, about(0, 0, dx=-dx, dy=-dy))
        out = img.copy()
        m = hole.astype(np.float32)[..., None] * strength
        out[..., :3] = np.clip(out[..., :3] + moved_grain * m * out[..., 3:], 0, 1)
        return out


class Eye:
    """One eye: its white, its pupil, and what is needed to close a lid over it."""

    def __init__(self, base, bare, box):
        x0, y0, x1, y1 = box
        rgb = unpremultiply(base)
        lum = rgb[..., :3] @ np.array([0.3, 0.59, 0.11], np.float32)
        chroma = rgb[..., :3].max(axis=2) - rgb[..., :3].min(axis=2)
        region = np.zeros((H, W), bool)
        region[y0 - Y0:y1 - Y0, x0 - X0:x1 - X0] = True
        white = region & (lum > 0.62) & (chroma < 0.16)
        dark = region & (lum < 0.3) & (chroma < 0.2)
        # The pupil is the dark blob that the white surrounds.
        ball = cv2.morphologyEx((white | dark).astype(np.uint8), cv2.MORPH_CLOSE, np.ones((7, 7), np.uint8))
        n, labels, stats, _ = cv2.connectedComponentsWithStats(ball, connectivity=8)
        ball = labels == (1 + np.argmax(stats[1:, cv2.CC_STAT_AREA]))
        # Its outline, with no dents in it where a glint on the white was not white enough.
        hull = cv2.convexHull(cv2.findContours(ball.astype(np.uint8), cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)[0][0])
        ball = cv2.fillPoly(np.zeros((H, W), np.uint8), [hull], 1) > 0
        pupil = dark & cv2.erode(ball.astype(np.uint8), np.ones((9, 9), np.uint8)).astype(bool)
        n, labels, stats, cents = cv2.connectedComponentsWithStats(pupil.astype(np.uint8), connectivity=8)
        k = 1 + np.argmax(stats[1:, cv2.CC_STAT_AREA])
        self.pupil_at = cents[k]                            # canvas pixels
        pupil = labels == k

        # The white as an ellipse: its middle, how it is tilted and its two radii.
        ys, xs = np.nonzero(ball)
        self.centre = np.array([xs.mean(), ys.mean()])
        cov = np.cov(np.stack([xs - xs.mean(), ys - ys.mean()]))
        val, vec = np.linalg.eigh(cov)
        long_axis = vec[:, 1] * (1 if vec[1, 1] > 0 else -1)     # points down the eye
        self.tilt = math.atan2(-long_axis[0], long_axis[1])       # radians the eye leans, clockwise
        self.ry, self.rx = 2 * math.sqrt(val[1]), 2 * math.sqrt(val[0])
        gx, gy = np.meshgrid(np.arange(W, dtype=np.float32), np.arange(H, dtype=np.float32))
        c, s = math.cos(self.tilt), math.sin(self.tilt)
        self.lx = c * (gx - self.centre[0]) + s * (gy - self.centre[1])
        self.ly = -s * (gx - self.centre[0]) + c * (gy - self.centre[1])
        self.white = cv2.GaussianBlur(ball.astype(np.float32), (0, 0), 0.8)
        self.hole = cv2.dilate(ball.astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * EYE_RIM + 5,) * 2)) > 0

        # The white with no pupil on it, and the pupil by itself: as dark as the picture is
        # darker there than the white would be.
        spot = cv2.dilate(pupil.astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (9, 9))) > 0
        blank = membrane_fill(base, spot, white & ~spot, steps=300)
        diff = np.clip((blank[..., :3] - base[..., :3]).mean(axis=2) / np.maximum(blank[..., :3].mean(axis=2) - 0.02, 0.05), 0, 1)
        alpha = np.where(spot, diff, 0).astype(np.float32)
        alpha = np.where(alpha > 0.06, alpha, 0)
        self.pupil = np.dstack([np.clip(base[..., :3] - (1 - alpha[..., None]) * blank[..., :3], 0, 1) * (alpha[..., None] > 0), alpha])
        rim = cv2.GaussianBlur(cv2.dilate(ball.astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * EYE_RIM + 1,) * 2)).astype(np.float32), (0, 0), 2.0)
        self.ball = blank * rim[..., None]                  # the white and its dark rim, no pupil
        self.bare = bare                                    # the head with fur where the eyes are
        self.box = box_of(self.hole, 14)

    def lids(self, upper, lower):
        """How much of each pixel the lids leave showing, and the edges of the two lids as
        lines. `upper` and `lower` are 0 (open) to 1 (right across)."""
        s = np.sqrt(np.clip(1 - (self.lx / (self.rx * 1.04)) ** 2, 0, 1))
        top = -self.ry * (1 - 2 * upper) * s                # the upper lid's edge, in the eye's own rows
        bottom = self.ry * (1 - 2 * lower) * s
        show = np.clip(self.ly - top + 0.5, 0, 1) * np.clip(bottom - self.ly + 0.5, 0, 1)
        inside = (np.abs(self.lx) < self.rx * 1.04)
        # The lines are kept a little inside the eye, so that a lid right across still shows
        # one, and where the two lids meet there is one line, not two.
        limit = 0.72 * self.ry * s
        thick = 0.8 + 4.4 * np.clip(s * 1.5, 0, 1)               # tapering to the corners of the eye
        line = np.zeros((H, W), np.float32)
        if upper > 0.03:
            at = np.clip(top, -limit, limit)
            line = np.maximum(line, np.clip(thick - np.abs(self.ly - at), 0, 1) * min(1.0, upper * 4))
        if lower > 0.03:
            at = np.clip(bottom, -limit, limit)
            line = np.maximum(line, np.clip(thick - np.abs(self.ly - at), 0, 1) * min(1.0, lower * 4))
        return show.astype(np.float32), line

    def draw(self, img, state, look, size):
        """Puts the eye on the bare head. `state` is (upper lid, lower lid), `look` how far
        the pupil has moved (pixels) and `size` how big it is."""
        y0, y1, x0, x1 = self.box
        ball, pupil = self.ball, self.pupil
        if look != (0, 0) or size != 1.0:
            px, py = self.pupil_at
            pupil = transform(pupil, about(px, py, 0, size, size, look[0], look[1]))
            pupil = pupil * self.white[..., None]
        eye = over(pupil[y0:y1, x0:x1], ball[y0:y1, x0:x1])
        out = img.copy()
        upper, lower = state
        if upper > 0 or lower > 0:
            show, line = self.lids(upper, lower)
            show, line = show[y0:y1, x0:x1], line[y0:y1, x0:x1]
            # The lid is the fur carried on over the eye, a little darker than the fur
            # round it, lighter along the top where it bulges and with a dark edge.
            white = self.white[y0:y1, x0:x1]
            lid = self.bare[y0:y1, x0:x1].copy()
            bulge = np.clip(0.95 - 0.09 * self.ly[y0:y1, x0:x1] / self.ry, 0.84, 1.06)
            lid[..., :3] *= bulge[..., None]
            lid = paint(lid, line, np.array(LID_LINE, np.float32))
            cover = (white * (1 - show))[..., None]
            # Shut, the dark rim round the eye is mostly gone: there is no white to set off.
            shut = float(np.clip((upper + lower - 0.6) / 0.4, 0, 1))
            eye = eye * (1 - 0.85 * shut * (1 - white[..., None]))
            eye = lid * cover + eye * (1 - cover)
            eye[..., 3] = np.maximum(eye[..., 3], cover[..., 0])
        out[y0:y1, x0:x1] = over(eye, self.bare[y0:y1, x0:x1])
        return out


class Rig:
    def __init__(self):
        base = load_base()
        self.base = base
        alpha = base[..., 3]
        self.grid = np.meshgrid(np.arange(W, dtype=np.float32), np.arange(H, dtype=np.float32))
        gx, gy = self.grid
        rgb = unpremultiply(base)
        r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
        self.feet = (FEET_X, FLOOR)
        fur = self.fur = Fur(base)
        solid = alpha > 0.99
        blue = fur.blue
        cream = (r > b + 0.02) & solid

        head_mask = poly_mask(HEAD)
        self.head_mask = head_mask
        on_head = head_mask > 0.5

        # ---- the head

        # The line of the mouth: in each column, the first row of cream under the blue. The
        # teeth stand in front of it, so it is drawn straight across behind them.
        lip = np.full(W, np.nan)
        for x in range(172, 598):
            col = cream[385 - Y0:470 - Y0, x - X0]
            if col.any() and not any(x0 - 3 <= x <= x1 + 3 for x0, _, x1, _ in TEETH):
                lip[x - X0] = np.argmax(col) + 385
        known = ~np.isnan(lip)
        xs = np.arange(W)
        lip = np.interp(xs, xs[known], lip[known])
        lip = np.convolve(np.pad(lip, 6, mode="edge"), np.ones(13) / 13, mode="valid")
        self.lip = lip.astype(np.float32)                   # cutout rows, by canvas column
        self.mouth_span = (xs[known].min() + X0, xs[known].max() + X0)

        # Its two teeth: what is pale above that line, down to a little below it.
        teeth = np.zeros((H, W), np.float32)
        for x0, y0, x1, y1 in TEETH:
            box = np.zeros((H, W), bool)
            box[y0 - Y0:y1 - Y0, x0 - X0:x1 - X0] = True
            pale = box & (np.minimum(np.minimum(r, g), b) > 0.42) & (rgb[..., :3].max(axis=2) - rgb[..., :3].min(axis=2) < 0.3)
            pale &= gy + Y0 < lip[None, :] + 3
            teeth = np.maximum(teeth, pale.astype(np.float32))
        tooth_hole = cv2.dilate(teeth, np.ones((7, 7), np.uint8)) > 0
        self.teeth = base * cv2.GaussianBlur(cv2.dilate(teeth, np.ones((3, 3), np.uint8)), (0, 0), 0.7)[..., None]
        self.tooth_columns = [((x0 + x1) // 2) for x0, _, x1, _ in TEETH]

        # The head with fur where the teeth stood, and then where the eyes were.
        above = gy + Y0 < lip[None, :] - 1
        fur_ok = blue & on_head & above & ~tooth_hole
        top = membrane_fill(base, tooth_hole & above, fur_ok, steps=300)
        top = fur.add(top, tooth_hole & above, (-34, -6))
        eye_holes = np.zeros((H, W), bool)
        eyes = {}
        for side, box in EYES.items():
            probe = Eye(base, base, box)
            eye_holes |= probe.hole
        bare = membrane_fill(top, eye_holes, fur_ok & ~eye_holes)
        bare = fur.add(bare, eye_holes, (0, -92), 0.9)
        for side, box in EYES.items():
            eyes[side] = Eye(top, bare, box)
        self.eyes = eyes
        self.head_bare = bare
        # The fur carried on a little below the line of the mouth, and the cream of the jaw
        # a little above it, so that neither shows a rim of the other when they part.
        rows = np.clip(np.round(lip[None, :] - Y0 - 3 - np.zeros((H, 1))).astype(int), 0, H - 1)
        cols = np.broadcast_to(np.arange(W)[None, :], (H, W))
        below = gy + Y0 >= lip[None, :] - 3
        self.fur_edge = (rows, cols, below)
        jaw = base.copy()
        rows_j = np.clip(np.round(lip[None, :] - Y0 + 4 - np.zeros((H, 1))).astype(int), 0, H - 1)
        up = gy + Y0 <= lip[None, :] + 4
        jaw[up] = base[rows_j, cols][up]
        self.jaw = jaw * head_mask[..., None]
        self.face_cache = {}

        # ---- the arms, and the body under them

        arm_mask = {"L": poly_mask(ARM_L_CUT + ARM_L_OUT), "R": poly_mask(ARM_R_CUT + ARM_R_OUT)}
        not_head = 1 - head_mask
        cream_near = cv2.dilate(cream.astype(np.uint8), np.ones((9, 9), np.uint8)) > 0
        self.arm, self.arm_strip, self.arm_fade, self.arm_root = {}, {}, {}, {}
        self.shoulder = {"L": SHOULDER_L, "R": SHOULDER_R}
        torso = base * not_head[..., None]
        for side, cut, inward in (("L", ARM_L_CUT, 1), ("R", ARM_R_CUT, -1)):
            m = arm_mask[side] * not_head
            self.arm[side] = base * m[..., None]
            # The side of the body that is next to the arm keeps the arm's shadow, and
            # goes with the arm while the arm is where the picture has it: a strip, fading
            # out, drawn only where it lies on the body.
            long = CUT_ON[side][0] + cut + CUT_ON[side][1]
            band = poly_mask(offset_line(long, -2 * inward) + offset_line(long, 60 * inward)[::-1], 3.0)
            self.arm_strip[side] = base * (band * (1 - m) * not_head)[..., None]
            # Where a moved arm lies on the body, the end of it that joins the body is
            # faded out: along its length from the shoulder, and along its cut edge.
            px, py = to_canvas(*SHOULDER[side])
            tx, ty = to_canvas(*ARM_TIP[side])
            ax, ay = (tx - px) / math.hypot(tx - px, ty - py), (ty - py) / math.hypot(tx - px, ty - py)
            along = (gx - px) * ax + (gy - py) * ay
            line = np.zeros((H, W), np.uint8)
            cv2.polylines(line, [np.round(np.array([to_canvas(*p) for p in cut])).astype(np.int32)], False, 255, 2)
            from_cut = cv2.distanceTransform(255 - line, cv2.DIST_L2, 5)
            self.arm_fade[side] = (smoothstep((along + 6) / 70) * smoothstep(from_cut / 26.0)).astype(np.float32)
            self.arm_root[side] = smoothstep((along - 4) / 58).astype(np.float32)

            # The body under the arm: inside the line of its side, from that line in as far
            # as the arm's shadow reaches, it is painted in with fur.
            outline = catmull(np.array(BODY_SIDE[side], np.float64), np.ones(len(BODY_SIDE[side])))[0]
            body_in = shape([to_canvas(*p) for p in list(map(tuple, outline)) + BODY_INSIDE[side]], smooth=False)
            body_in = cv2.GaussianBlur(body_in, (0, 0), 0.9)
            shadowed = poly_mask(offset_line(long, -4 * inward) + offset_line(long, 46 * inward)[::-1]) > 0.5
            patch = (body_in > 0.02) & ((m > 0.02) | shadowed) & ~cream_near & (not_head > 0.5)
            beyond = poly_mask(offset_line(long, 46 * inward) + offset_line(long, 90 * inward)[::-1]) > 0.5
            filled = membrane_fill(base, patch, beyond & blue & ~patch, steps=500)
            # Dark right under the jaw, as the picture is there.
            under_jaw = np.clip(0.42 + (gy + Y0 - 528) / 42.0 * 0.58, 0.42, 1.0)
            filled[..., :3] *= np.where(patch, under_jaw, 1.0)[..., None]
            filled = fur.add(filled, patch, (inward * 20, 80))
            # Lighter towards the new edge, as the picture is lit along every edge.
            edge_line = np.zeros((H, W), np.uint8)
            cv2.polylines(edge_line, [np.round(np.array([to_canvas(*p) for p in outline])).astype(np.int32)], False, 255, 2)
            rim = np.exp(-cv2.distanceTransform(255 - edge_line, cv2.DIST_L2, 5) / 7.0)
            filled[..., :3] = np.clip(filled[..., :3] * (1 + 0.12 * rim[..., None]), 0, 1)
            zone = np.maximum(m, cv2.GaussianBlur(patch.astype(np.float32), (0, 0), 5.0) * (patch | (alpha > 0.5)) * np.clip(body_in * 2, 0, 1))
            under = filled[..., :3] * body_in[..., None]
            torso = torso * (1 - zone)[..., None] + np.dstack([under, body_in]) * zone[..., None]

        # ---- the feet, behind the hem

        self.foot, self.sole = {}, {}
        foot_all = np.zeros((H, W), np.float32)
        low = gy + Y0 >= FEET_TOP
        warm = cv2.GaussianBlur(np.clip(((r - b) / np.maximum(r, 0.08) + 0.05) / 0.2, 0, 1) * (alpha > 0.3), (0, 0), 0.7) * low
        furry = cv2.GaussianBlur(((b > r + 0.03) & (alpha > 0.3)).astype(np.float32), (0, 0), 0.7)
        furry = np.clip((furry - 0.25) / 0.5, 0, 1)
        near_fur = cv2.dilate(furry, np.ones((7, 7), np.uint8)) > 0.05
        for side in "LR":
            zone = shape([to_canvas(*p) for p in FOOT[side]])
            seen = warm * (zone > 0.5)
            # What the fur hides of the foot is painted in from what shows of it, and so is
            # a rim next to the fur, where the picture has the two mixed.
            core = seen * ~near_fur
            # All of the foot, what the fur hides too. Above the ankle the picture has gaps
            # between the points of the fur, where its black background showed; the foot is
            # carried on across them, or it would have holes in it when it hangs down.
            whole = (zone > 0.5) & (alpha > 0.5)
            closed = cv2.morphologyEx(whole.astype(np.uint8), cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (13, 13)))
            flood = closed.copy()
            cv2.floodFill(flood, None, (0, 0), 2)
            closed = ((flood != 2) | (closed > 0)) & (zone > 0.5) & (gy + Y0 < ANKLE[side][1] + 6)
            gaps = closed & ~whole
            whole |= closed
            hidden = whole & (core < 0.5) & ((furry > 0.02) | near_fur | gaps)
            layer = membrane_fill(base * core[..., None], hidden, (core > 0.95) & (zone > 0.5), steps=500)
            # Darker the further up under the fur it goes.
            shade = np.clip(1 - (ANKLE[side][1] - 20 - (gy + Y0)) / 110.0, 0.6, 1)
            tone = unpremultiply(layer)[..., :3] * np.where(hidden, shade, 1)[..., None]
            tone = np.where((hidden | (core > 0.5))[..., None], tone, rgb[..., :3])
            # Where it shows, it is exactly as see-through as the picture is there and the
            # fur in front of it is not; where the fur hides it, it is all there.
            a = np.where(whole, np.maximum(alpha * (1 - furry), cv2.GaussianBlur(hidden.astype(np.float32), (0, 0), 0.8)), alpha * (1 - furry)) * (zone > 0.5)
            layer = np.dstack([tone * a[..., None], a]).astype(np.float32)
            self.foot[side] = layer
            foot_all = np.maximum(foot_all, seen)
        # The fur in front of the feet takes the blue of the fur round it at its edge,
        # where the picture has it mixed with the cream behind.
        fur_blue = cv2.GaussianBlur(rgb[..., :3] * blue[..., None], (0, 0), 3) / np.maximum(cv2.GaussianBlur(blue.astype(np.float32), (0, 0), 3), 1e-3)[..., None]
        zones = np.maximum(shape([to_canvas(*p) for p in FOOT["L"]]), shape([to_canvas(*p) for p in FOOT["R"]])) > 0.5
        zones = (cv2.dilate(zones.astype(np.uint8), np.ones((17, 17), np.uint8)) > 0) & low     # and a little way round them
        mixed = zones & (foot_all > 0.02) & (furry > 0.02)
        torso_a = torso[..., 3] * np.where(zones, furry, 1.0)
        torso_rgb = np.where(mixed[..., None], fur_blue, unpremultiply(torso)[..., :3])
        torso = np.dstack([torso_rgb * torso_a[..., None], torso_a])

        # ---- the top of the body, under the head

        neck = poly_mask(NECK, 1.5)
        src_y = (NECK_ROW - Y0) + 2 + ((NECK_ROW - Y0) - gy) * 0.55
        up = cv2.remap(torso, gx, src_y.astype(np.float32), cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
        depth = np.clip(((NECK_ROW - Y0) - gy) / 50.0, 0, 1)
        up[..., :3] *= (0.86 - 0.3 * depth)[..., None]
        up = up * (neck * (gy < NECK_ROW - Y0 + 1) * head_mask)[..., None]      # only ever under the head
        self.torso = over(torso, up)

        # ---- the soles of its feet, for when it sits: painted, in the feet's own colours
        tones = unpremultiply(self.foot["R"])[..., :3][self.foot["R"][..., 3] > 0.98]
        lum = tones @ np.array([0.3, 0.59, 0.11], np.float32)
        self.cream = (np.median(tones[lum > np.percentile(lum, 80)], axis=0), np.median(tones[lum < np.percentile(lum, 35)], axis=0))
        self.sole = {side: paint_sole(side, *self.cream) for side in "LR"}

    # ---- the head, put together

    def face(self, eyes, look, pupil):
        key = (tuple(eyes), tuple(look), pupil)
        if key not in self.face_cache:
            if len(self.face_cache) > 24:
                self.face_cache.clear()
            img = self.head_bare
            for side, state in zip("LR", eyes):
                img = self.eyes[side].draw(img, state, tuple(look), pupil)
            # Fur carried on below the line of the mouth.
            rows, cols, below = self.fur_edge
            img = img.copy()
            img[below] = img[rows, cols][below]
            self.face_cache[key] = img
        return self.face_cache[key]

    def mouth_shape(self, mouth, mouth_w):
        """How far the upper lip is pushed up and the jaw pressed down, by canvas column."""
        x = np.arange(W) + X0
        half = np.where(x < MOUTH_MID, MOUTH_HALF[0], MOUTH_HALF[1]) * mouth_w
        u = np.clip((x - MOUTH_MID) / half, -1, 1)
        prof = (1 - np.abs(u) ** 2.6) ** 0.9
        return (58 * mouth * prof).astype(np.float32), (46 * mouth * prof).astype(np.float32), u.astype(np.float32)

    def head_layer(self, eyes=((0, 0), (0, 0)), look=(0, 0), pupil=1.0, mouth=0.0, mouth_w=1.0, ears=(0.0, 0.0), in_mouth=(), **_):
        face = self.face(eyes, look, pupil)
        gx, gy = self.grid
        if not mouth and not any(ears):
            return over(self.teeth, self.base * self.head_mask[..., None] if eyes == ((0, 0), (0, 0)) and look == (0, 0) and pupil == 1.0
                        else self.merge_rest(face))
        up, down, u = self.mouth_shape(mouth, mouth_w)
        lip = self.lip[None, :] - Y0
        top_edge = lip - up[None, :]
        if mouth_w >= 0.95:
            src_y = gy + up[None, :]
        else:
            # A small mouth only moves the fur just above it, not the eyes.
            reach = 50 + 420 * mouth_w ** 3
            src_y = gy + up[None, :] * np.clip(1 - (top_edge - gy) / reach, 0, 1) ** 1.5
        src_y = src_y.astype(np.float32)
        # The ears: each bends sideways above its root, more the higher up it is.
        bend = np.zeros_like(gx)
        if any(ears):
            height = np.clip((EAR_ROOT - Y0 - src_y) / EAR_LENGTH, 0, 1.3) ** 1.7
            left = 1 - smoothstep((gx + X0 - (EAR_NOTCH - 22)) / 44)
            bend = (ears[0] * left + ears[1] * (1 - left)) * height
        top = cv2.remap(face, gx - bend, src_y, cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT)
        mask = cv2.remap(self.head_mask, gx - bend, src_y, cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT)
        top = top * (mask * np.clip(top_edge - gy + 0.5, 0, 1))[..., None]
        if not mouth:
            jaw = self.jaw * np.clip(gy - lip + 0.5, 0, 1)[..., None]
            return over(self.teeth, over(top, jaw))

        # The jaw: pressed down from the line of the mouth towards its bottom edge.
        bottom = JAW_BOTTOM - Y0
        low_edge = lip + down[None, :]
        t = np.clip((gy - low_edge) / np.maximum(bottom - low_edge, 1), 0, 1)
        jaw_y = np.where(gy < bottom, lip + t * (bottom - lip), gy)
        jaw = cv2.remap(self.jaw, gx, jaw_y.astype(np.float32), cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT)
        jaw = jaw * np.clip(gy - low_edge + 0.5, 0, 1)[..., None]

        # The inside of the mouth: deep red, darker under the upper lip, with a tongue
        # lying on the jaw.
        gap = np.maximum(up + down, 1e-3)[None, :]
        v = np.clip((gy - top_edge) / gap, 0, 1)
        opening = np.clip(gy - top_edge + 1.5, 0, 1) * np.clip(low_edge - gy + 1.5, 0, 1) * (gap > 1.0) * (np.abs(u) < 1)[None, :]
        inside = np.array(MOUTH_DEEP, np.float32) + (np.array(MOUTH_RED, np.float32) - np.array(MOUTH_DEEP, np.float32)) * (v ** 1.5)[..., None]
        shadow = np.clip((gy - top_edge) / 9.0, 0.35, 1)
        inside = inside * shadow[..., None]
        px = (gx + X0 - MOUTH_MID) / (np.where(gx + X0 < MOUTH_MID, MOUTH_HALF[0], MOUTH_HALF[1]) * mouth_w)
        rise = min(1.0, mouth * 1.6)
        d = (px / 0.60) ** 2 + ((v - 1.08) / (0.62 * rise + 0.05)) ** 2
        tongue = np.clip((1 - d) * 7, 0, 1)
        lit = 1 - 0.30 * np.clip(d, 0, 1) + 0.10 * np.clip(1 - ((px + 0.12) / 0.25) ** 2 - ((v - 0.72) / 0.14) ** 2, 0, 1)
        groove = 1 - 0.16 * np.exp(-(px / 0.035) ** 2) * np.clip((v - 0.55) / 0.3, 0, 1)
        inside = inside * (1 - tongue[..., None]) + (np.array(TONGUE, np.float32) * (lit * groove)[..., None]) * tongue[..., None]
        mouth_layer = np.dstack([inside * opening[..., None], opening])
        if in_mouth:
            # Something in its mouth: in front of the tongue, behind its lips and teeth.
            thing = np.zeros((H, W, 4), np.float32)
            for name, x, y, opts in in_mouth:
                put(thing, name, *to_canvas(x, y), **opts)
            mouth_layer = over(thing * opening[..., None], mouth_layer)

        teeth = self.teeth
        shift = np.zeros((H, W), np.float32)
        for (x0, _, x1, _), col in zip(TEETH, self.tooth_columns):
            shift[:, x0 - X0 - 6:x1 - X0 + 6] = down[col - X0]
        teeth = cv2.remap(teeth, gx, gy - shift, cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT)
        return over(teeth, over(top, over(jaw, mouth_layer)))

    def merge_rest(self, face):
        """The head with its mouth shut: the face above the line of the mouth, the picture
        below it."""
        gy = self.grid[1]
        lip = self.lip[None, :] - Y0
        m = (self.head_mask * np.clip(lip - gy + 0.5, 0, 1))[..., None]
        return face * m + self.base * self.head_mask[..., None] * (1 - m)

    # ---- where each part goes

    def body_matrix(self, lean=0.0, squash=0.0, dx=0.0, dy=0.0, turn=1.0, spin=0.0, **_):
        fx, fy = to_canvas(*self.feet)
        m = about(fx, fy, lean, (1 + 0.6 * squash) * turn, 1 - squash, dx, dy)
        if spin:
            cx, cy = m @ np.array([fx, fy - 330, 1.0])
            m = compose(about(cx, cy, spin), m)
        return m

    def upper_matrix(self, crouch=0.0, **spec):
        """Everything but the feet: sunk by the crouch, then moved with the body."""
        return compose(self.body_matrix(**spec), about(0, 0, dy=crouch * CROUCH))

    def head_matrix(self, head=0.0, head_dx=0.0, head_dy=0.0, head_squash=0.0, **spec):
        nx, ny = to_canvas(*NECK_PIVOT)
        m = about(nx, ny, head, 1 + 0.5 * head_squash, 1 - head_squash, head_dx, head_dy)
        return compose(self.upper_matrix(**spec), m)

    def arm_matrix(self, side, arm=(0.0, 0.0), reach=(1.0, 1.0), stretch=(1.0, 1.0), **spec):
        i = "LR".index(side)
        sx, sy = to_canvas(*self.shoulder[side])
        way = (1 if side == "L" else -1) * (1 if reach[i] >= 0 else -1)
        m = compose(about(sx, sy, way * arm[i]), about(sx, sy, 0, reach[i], 1.0))
        if stretch[i] != 1.0:
            # Longer or shorter along its own length.
            tx, ty = to_canvas(*ARM_TIP[side])
            ang = math.degrees(math.atan2(ty - sy, tx - sx))
            m = compose(m, about(sx, sy, ang), about(sx, sy, 0, stretch[i], 1.0), about(sx, sy, -ang))
        return compose(self.upper_matrix(**spec), m)

    def foot_matrix(self, side, lift=(0.0, 0.0), tip=(0.0, 0.0), spread=0.0, step=(0.0, 0.0), **spec):
        i = "LR".index(side)
        ax, ay = to_canvas(*ANKLE[side])
        out = -spread if side == "L" else spread
        return compose(self.body_matrix(**spec), about(ax, ay + 30, tip[i], 1.0, 1.0, out + step[i], -lift[i]))

    def place(self, point, part="head", **spec):
        """Where a point of the picture (cutout pixels) ends up on the canvas in a pose,
        going with the part named."""
        if part == "head":
            m = self.head_matrix(**spec)
        elif part in ("arm_l", "arm_r"):
            m = self.arm_matrix(part[-1].upper(), **spec)
        else:
            m = self.upper_matrix(**spec)
        return m @ np.array([*to_canvas(*point), 1.0])

    # ---- drawing a pose

    def torso_layer(self, belly=0.0, hem=0.0, **_):
        if not belly and not hem:
            return self.torso
        gx, gy = self.grid
        sx, sy = gx, gy
        if belly:
            # The belly pushed in (positive) or out, round its middle.
            bx, by = to_canvas(*BELLY)
            d2 = ((gx - bx) / 150.0) ** 2 + ((gy - by) / 135.0) ** 2
            k = 1 + 0.30 * belly * np.exp(-d2 * 1.6)
            sx, sy = bx + (gx - bx) * k, by + (gy - by) * k
        if hem:
            # The hem swung sideways, more the lower it hangs.
            hang = np.clip((gy - (HEM_ROW - Y0)) / (FLOOR - 30 - HEM_ROW), 0, 1.2) ** 1.6
            sx = sx - hem * hang
        return cv2.remap(self.torso, sx.astype(np.float32), sy.astype(np.float32), cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT)

    def pose(self, front=(False, False), flash=0.0, sit=0.0, soles=(0.0, 0.0), **spec):
        feet = None
        for side in "LR":
            layer = placed(self.foot[side], self.foot_matrix(side, **spec))
            feet = layer if feet is None else over(layer, feet)
        if sit:
            feet = feet * (1 - sit)
        upper = self.upper_matrix(**spec)
        torso = placed(self.torso_layer(**spec), upper)
        img = over(torso, feet)
        on_body = torso[..., 3]
        head = placed(self.head_layer(**spec), self.head_matrix(**spec))
        arms = []
        for i, side in enumerate("LR"):
            m = self.arm_matrix(side, **spec)
            angle = abs(spec.get("arm", (0, 0))[i])
            across = spec.get("reach", (1, 1))[i] < 0.999
            flipped = across or spec.get("stretch", (1, 1))[i] != 1.0
            arm = placed(self.arm[side], m)
            k = 1.0 if flipped else min(1.0, angle / 8.0)
            if across:
                # Swung across its front, the arm comes out of the fur at its shoulder.
                arm = arm * (placed(self.arm_root[side], m) * cv2.GaussianBlur(on_body, (0, 0), 1.5))[..., None]
            elif k:
                fade = placed(self.arm_fade[side], m) if moved(m) else self.arm_fade[side]
                arm = arm * (1 - k * on_body * (1 - fade))[..., None]
            layer = arm
            if not flipped:
                strip = placed(self.arm_strip[side], m) * (on_body * (1 - k))[..., None]
                layer = over(arm, strip)
            if across:
                # An arm across its front throws a soft shadow on the fur behind it.
                shade = cv2.GaussianBlur(arm[..., 3], (0, 0), 7)
                shade = transform(shade, about(0, 0, dx=5, dy=9)) * 0.42
                layer = (layer, shade)
            arms.append(layer)

        def add(img, layer):
            if isinstance(layer, tuple):
                layer, shade = layer
                img = img.copy()
                img[..., :3] *= (1 - shade * (1 - layer[..., 3]))[..., None]
            return over(layer, img)
        for i in range(2):
            if not front[i]:
                img = add(img, arms[i])
        img = over(head, img)
        for i in range(2):
            if front[i]:
                img = add(img, arms[i])
        if sit:
            body = self.body_matrix(**spec)
            for i, side in enumerate("LR"):
                sole, (hx, hy) = self.sole[side]
                m = compose(body, about(0, 0, dy=(1 - sit) * 40), about(hx, hy, soles[i]))
                layer = transform(sole, m)
                shade = transform(cv2.GaussianBlur(layer[..., 3], (0, 0), 6), about(0, 0, dy=5)) * 0.38 * sit
                img[..., :3] *= (1 - shade * (1 - layer[..., 3]))[..., None]
                img = over(layer * sit, img)
        back, top = effects(spec)
        if back is not None:
            img = over(img, back)
        if top is not None:
            img = over(top, img)
        if flash:
            a = img[..., 3:]
            img = np.dstack([img[..., :3] + (a - img[..., :3]) * flash, a[..., 0]])
        return img

    @property
    def anchor(self):
        fx, fy = to_canvas(*self.feet)
        return [round(float(fx) * OUT, 1), round(float(fy) * OUT, 1)]


CROUCH = 26                                 # how far it sinks when it sits


def load_base():
    rgba = np.asarray(Image.open(HERE / "cutout.png").convert("RGBA"), np.float32) / 255
    rgba[..., :3] *= rgba[..., 3:]
    base = np.zeros((H, W, 4), np.float32)
    h, w = rgba.shape[:2]
    sx0, sy0 = max(X0, 0), max(Y0, 0)
    sx1, sy1 = min(X1, w), min(Y1, h)
    base[sy0 - Y0:sy1 - Y0, sx0 - X0:sx1 - X0] = rgba[sy0:sy1, sx0:sx1]
    return base


def to_image(img, out=OUT):
    small = cv2.resize(img, (int(round(W * out)), int(round(H * out))), interpolation=cv2.INTER_AREA)
    return Image.fromarray((unpremultiply(small) * 255 + 0.5).astype(np.uint8), "RGBA")




# ---------------------------------------------------------------- things painted from shapes

def _grid(size, scale=SS):
    """Coordinates of a square of `size` pixels, from its middle, drawn `scale` times finer."""
    n = size * scale
    y, x = np.mgrid[0:n, 0:n].astype(np.float32)
    return (x - n / 2 + 0.5) / scale, (y - n / 2 + 0.5) / scale


def _finish(rgb, alpha, size):
    img = np.dstack([np.clip(rgb, 0, 1) * alpha[..., None], alpha]).astype(np.float32)
    return cv2.resize(img, (size, size), interpolation=cv2.INTER_AREA)


def _ball(u, v, light=(-0.42, -0.62, 0.66)):
    """How brightly a ball is lit at (u, v), each -1 to 1 across it: 0 to 1."""
    z = np.sqrt(np.clip(1 - u * u - v * v, 0, 1))
    return np.clip(u * light[0] + v * light[1] + z * light[2], 0, 1)


def _edge(d, soft=1.0):
    """1 inside a shape and 0 outside it, from how far inside each pixel is, in pixels."""
    return np.clip(d / soft + 0.5, 0, 1)


def make_apple(bites=0):
    """A red apple, lit like the picture: 104 pixels across, with up to three bites out of it."""
    size, r = 190, 52.0
    x, y = _grid(size)
    lobes = np.minimum(np.hypot((x + 0.17 * r) / 0.86, (y - 0.03 * r) / 0.95), np.hypot((x - 0.17 * r) / 0.86, (y - 0.03 * r) / 0.95))
    body = _edge(r - lobes)
    lit = _ball(x / (r * 1.06), (y - 0.03 * r) / (r * 1.0))
    red, deep = np.array([0.90, 0.13, 0.13], np.float32), np.array([0.40, 0.02, 0.07], np.float32)
    rgb = deep + (red - deep) * (0.12 + 0.88 * lit ** 0.9)[..., None]
    rgb += np.array([0.10, 0.30, 0.05], np.float32) * np.exp(-((x / (0.5 * r)) ** 2 + ((y + 0.72 * r) / (0.3 * r)) ** 2))[..., None] * 0.9
    rgb *= (1 - 0.5 * np.exp(-((x / (0.2 * r)) ** 2 + ((y + 0.86 * r) / (0.13 * r)) ** 2)))[..., None]     # the dip the stalk grows from
    rgb += np.exp(-(((x + 0.40 * r) / (0.17 * r)) ** 2 + ((y + 0.40 * r) / (0.24 * r)) ** 2))[..., None] * 0.75  # a glint
    alpha = body
    # Bites: scallops out of its side, with the pale flesh showing round them.
    flesh, flesh_dark = np.array([1.0, 0.95, 0.76], np.float32), np.array([0.90, 0.80, 0.52], np.float32)
    for cx, cy, br in ((0.98, -0.30, 0.56), (0.78, 0.52, 0.50), (0.30, -0.02, 0.52), (-0.25, 0.75, 0.5))[:bites]:
        gone = np.minimum(np.hypot(x - cx * r, y - cy * r), np.hypot(x - (cx + 0.2) * r, y - (cy + 0.34) * r)) - br * r
        gone = np.minimum(gone, np.hypot(x - (cx + 0.16) * r, y - (cy - 0.36) * r) - br * r * 0.9)
        near = np.clip(1 - gone / (0.16 * r), 0, 1)
        shade = flesh_dark + (flesh - flesh_dark) * np.clip(gone / (0.14 * r), 0, 1)[..., None]
        rgb = rgb * (1 - near[..., None]) + shade * near[..., None]
        alpha = alpha * _edge(gone)
    # The stalk, and a leaf.
    t = np.clip((-(y + 0.74 * r)) / (0.52 * r), 0, 1)
    stalk = _edge(0.055 * r - np.abs(x - 0.04 * r - 0.16 * r * t * t)) * (y < -0.72 * r) * (y > -1.27 * r)
    rgb = rgb * (1 - stalk[..., None]) + np.array([0.36, 0.22, 0.10], np.float32) * stalk[..., None]
    alpha = np.maximum(alpha, stalk)
    a = math.radians(-28)
    lx, ly = (x - 0.40 * r) * math.cos(a) - (y + 1.02 * r) * math.sin(a), (x - 0.40 * r) * math.sin(a) + (y + 1.02 * r) * math.cos(a)
    leaf = _edge((1 - np.hypot(lx / (0.36 * r), ly / (0.17 * r) * (1 + 0.5 * np.abs(lx) / (0.36 * r)))) * 0.17 * r)
    green = np.array([0.20, 0.52, 0.14], np.float32) + np.array([0.25, 0.30, 0.10], np.float32) * np.clip(0.5 - ly / (0.3 * r), 0, 1)[..., None]
    green *= (1 - 0.25 * np.exp(-(ly / (0.02 * r)) ** 2))[..., None]
    rgb = rgb * (1 - leaf[..., None]) + green * leaf[..., None]
    alpha = np.maximum(alpha, leaf)
    return _finish(rgb, alpha, size)


def make_star():
    """A four-pointed sparkle: white in the middle, yellow, and orange at its points, in a glow."""
    size, r = 120, 44.0
    x, y = _grid(size)
    d = (np.abs(x) / r) ** 0.58 + (np.abs(y) / r) ** 0.58
    star = _edge((1 - d) * r * 0.5)
    rad = np.hypot(x, y) / r
    rgb = np.array(STAR_EDGE, np.float32) + (np.array(STAR, np.float32) - np.array(STAR_EDGE, np.float32)) * np.clip(1.6 - 2.2 * rad, 0, 1)[..., None]
    rgb = rgb + (1 - rgb) * np.clip(1 - rad / 0.3, 0, 1)[..., None]
    glow = 0.45 * np.exp(-(rad / 0.55) ** 2)
    alpha = np.maximum(star, glow)
    rgb = np.where(star[..., None] > 0.5, rgb, np.array(STAR, np.float32))
    return _finish(rgb, alpha, size)


def make_glow():
    size, r = 200, 90.0
    x, y = _grid(size, 1)
    rad = np.hypot(x, y) / r
    alpha = 0.85 * np.exp(-(rad / 0.42) ** 2) * np.clip(1.6 - rad * 1.6, 0, 1)
    rgb = np.array([1.0, 0.92, 0.55], np.float32) + (1 - np.array([1.0, 0.92, 0.55], np.float32)) * np.clip(1 - rad / 0.3, 0, 1)[..., None]
    return _finish(rgb, alpha.astype(np.float32), size)


def make_dust():
    """A puff of dust: a few soft balls, lighter on top."""
    size = 150
    x, y = _grid(size, 2)
    alpha = np.zeros_like(x)
    lit = np.zeros_like(x)
    for cx, cy, r in ((0, 6, 34), (-30, 14, 24), (30, 12, 26), (-8, -16, 24), (20, -10, 20)):
        d = np.hypot(x - cx, y - cy) / r
        a = np.clip((1 - d) * 3.2, 0, 1)
        lit = np.where(a > alpha, _ball((x - cx) / r, (y - cy) / r), lit)
        alpha = np.maximum(alpha, a)
    low, high = np.array([0.66, 0.63, 0.62], np.float32), np.array([0.97, 0.96, 0.93], np.float32)
    rgb = low + (high - low) * (0.25 + 0.75 * lit)[..., None]
    return _finish(rgb, (alpha * 0.9).astype(np.float32), size)


def make_bubble():
    """A bubble: nearly clear in the middle, with a bright rim and a glint."""
    size, r = 130, 56.0
    x, y = _grid(size)
    rad = np.hypot(x, y) / r
    disc = _edge((1 - rad) * r)
    alpha = disc * (0.20 + 0.62 * rad ** 5)
    rgb = np.ones(x.shape + (3,), np.float32) * np.array([0.78, 0.93, 1.0], np.float32)
    rgb += 0.2 * (rad ** 5)[..., None]
    glint = np.exp(-(((x + 0.40 * r) / (0.20 * r)) ** 2 + ((y + 0.42 * r) / (0.12 * r)) ** 2))
    glint += 0.6 * np.exp(-(((x - 0.45 * r) / (0.10 * r)) ** 2 + ((y - 0.42 * r) / (0.07 * r)) ** 2))
    alpha = np.maximum(alpha, np.clip(glint, 0, 1) * 0.95 * disc)
    rgb = rgb + (1 - rgb) * np.clip(glint, 0, 1)[..., None]
    return _finish(rgb, alpha.astype(np.float32), size)


def make_pom():
    """Eight short rays round a point: what a smack on its belly throws off."""
    size, r = 150, 66.0
    x, y = _grid(size)
    alpha = np.zeros_like(x)
    for k in range(8):
        a = k * math.pi / 4 + 0.2
        along, across = x * math.cos(a) + y * math.sin(a), -x * math.sin(a) + y * math.cos(a)
        t = np.clip((along - 0.42 * r) / (0.58 * r), 0, 1)
        width = (5.0 if k % 2 == 0 else 3.4) * np.sin(np.pi * np.clip(t, 0.02, 0.98)) ** 0.6
        alpha = np.maximum(alpha, _edge(width - np.abs(across)) * (along > 0.42 * r) * (along < r))
    rad = np.hypot(x, y) / r
    rgb = np.array(STAR_EDGE, np.float32) + (np.array([1.0, 0.98, 0.78], np.float32) - np.array(STAR_EDGE, np.float32)) * np.clip(1.75 - 1.5 * rad, 0, 1)[..., None]
    return _finish(rgb, alpha.astype(np.float32), size)


def make_crumb():
    size = 26
    x, y = _grid(size)
    alpha = _edge(7.0 - np.hypot(x * 0.9 + 0.2 * y, y * 1.2))
    rgb = np.array([1.0, 0.93, 0.70], np.float32) * (0.8 + 0.2 * _ball(x / 8, y / 8))[..., None]
    return _finish(rgb, alpha, size)


def make_heart():
    size, r = 110, 40.0
    x, y = _grid(size)
    u, v = x / r * 1.25, -(y - 0.1 * r) / r * 1.25
    f = (u * u + v * v - 1) ** 3 - u * u * v ** 3
    heart = np.clip(-f * 14 + 0.5, 0, 1)
    lit = _ball(x / (r * 1.1), y / (r * 1.1))
    rgb = np.array([0.80, 0.10, 0.28], np.float32) + np.array([0.20, 0.34, 0.30], np.float32) * lit[..., None]
    rgb += np.exp(-(((x + 0.36 * r) / (0.14 * r)) ** 2 + ((y + 0.30 * r) / (0.18 * r)) ** 2))[..., None] * 0.6
    return _finish(rgb, heart.astype(np.float32), size)


SPRITES = {}


def sprite(name):
    if name not in SPRITES:
        SPRITES[name] = {"star": make_star, "glow": make_glow, "dust": make_dust, "bubble": make_bubble, "pom": make_pom,
                         "crumb": make_crumb, "heart": make_heart, "apple": make_apple, "apple1": lambda: make_apple(1),
                         "apple2": lambda: make_apple(2), "apple3": lambda: make_apple(3)}[name]()
    return SPRITES[name]


def put(layer, name, x, y, rot=0.0, scale=1.0, alpha=1.0, wide=1.0, **_):
    """Draws a thing on a layer with its middle at canvas pixel (x, y)."""
    if alpha <= 0.003 or scale <= 0.01:
        return
    img = sprite(name)
    h, w = img.shape[:2]
    half = int(math.ceil(max(w, h) * scale * 0.75)) + 2
    x0, y0 = int(math.floor(x)) - half, int(math.floor(y)) - half
    x1, y1 = x0 + 2 * half, y0 + 2 * half
    cx0, cy0, cx1, cy1 = max(0, x0), max(0, y0), min(W, x1), min(H, y1)
    if cx0 >= cx1 or cy0 >= cy1:
        return
    c, s = math.cos(math.radians(rot)) * scale, math.sin(math.radians(rot)) * scale
    a = np.array([[c * wide, -s], [s * wide, c]])
    t = np.array([x - cx0, y - cy0]) - a @ np.array([w / 2, h / 2])
    piece = cv2.warpAffine(img, np.hstack([a, t[:, None]]), (cx1 - cx0, cy1 - cy0), flags=cv2.INTER_LINEAR, borderValue=0)
    layer[cy0:cy1, cx0:cx1] = over(piece * alpha, layer[cy0:cy1, cx0:cx1])


def effects(spec):
    """The things a pose asks for with `fx`, as (behind it, in front of it). Each entry is
    (name, x, y, options) in canvas pixels; `back` in the options puts it behind."""
    back = front = None
    for name, x, y, opts in spec.get("fx", ()):
        if opts.get("back"):
            back = np.zeros((H, W, 4), np.float32) if back is None else back
            put(back, name, x, y, **opts)
        else:
            front = np.zeros((H, W, 4), np.float32) if front is None else front
            put(front, name, x, y, **opts)
    return back, front


SOLE = {"L": ((234, 862), -12), "R": ((498, 864), 12)}     # the middle of each sole, and how it is turned out


def paint_sole(side, light, dark):
    """The sole of a foot seen from in front, with its three claws standing up behind it:
    a layer, and the heel it turns about (canvas pixels)."""
    (mx, my), turn = SOLE[side]
    cx, cy = to_canvas(mx, my)
    n = SS
    y, x = np.mgrid[0:H * n, 0:W * n].astype(np.float32)
    x, y = (x + 0.5) / n - cx, (y + 0.5) / n - cy
    box = (slice(int((cy - 110) * n), int((cy + 70) * n)), slice(int((cx - 100) * n), int((cx + 100) * n)))
    x, y = x[box], y[box]
    a = math.radians(turn)
    u, v = x * math.cos(a) + y * math.sin(a), -x * math.sin(a) + y * math.cos(a)
    light, dark = np.asarray(light, np.float32), np.asarray(dark, np.float32)
    rgb = np.zeros(x.shape + (3,), np.float32)
    alpha = np.zeros_like(x)
    # Claws first: stubby cones, paler than the foot, leaning apart.
    pale = np.minimum(light * 1.10 + 0.03, 1.0)
    for k, lean in ((-1, -24), (0, 0), (1, 24)):
        b = math.radians(lean)
        px, py = u - k * 33.0, v + 26.0
        cu, cv_ = px * math.cos(b) + py * math.sin(b), -px * math.sin(b) + py * math.cos(b)
        t = np.clip(-cv_ / 44.0, 0, 1)                      # 0 at its root, 1 at its point
        half = 19.0 * (1 - t ** 1.5) ** 0.75
        claw = _edge(half - np.abs(cu)) * (cv_ < 10) * (cv_ > -44.0)
        lit = np.clip(0.70 - 0.50 * cu / np.maximum(half, 1) + 0.10 * t, 0, 1)
        tone = dark + (pale - dark) * lit[..., None]
        tone = tone + (1 - tone) * (np.exp(-((cu + 0.35 * half) / 3.5) ** 2) * 0.30 * (t < 0.75))[..., None]
        rgb = rgb * (1 - claw[..., None]) + tone * claw[..., None]
        alpha = np.maximum(alpha, claw)
    # The sole: an egg, lit from above and darker round its lower edge.
    d = np.hypot(u / 58.0, (v - 4) / (46.0 + 3.0 * np.clip(v / 40, -1, 1)))
    sole = _edge((1 - d) * 46.0)
    lit = _ball(u / 62.0, (v - 4) / 52.0, (-0.22, -0.55, 0.80))
    tone = dark + (light - dark) * np.clip(0.30 + 0.85 * lit, 0, 1)[..., None]
    tone = tone * (1 - 0.22 * np.clip((d - 0.78) / 0.22, 0, 1) * (v > -6))[..., None]
    tone = tone * (1 - 0.30 * np.clip((d - 0.86) / 0.14, 0, 1) * (v < -6))[..., None]      # where the claws' roots shade it
    rgb = rgb * (1 - sole[..., None]) + tone * sole[..., None]
    alpha = np.maximum(alpha, sole)
    full = np.zeros((H * n, W * n, 4), np.float32)
    full[box] = np.dstack([rgb * alpha[..., None], alpha])
    return cv2.resize(full, (W, H), interpolation=cv2.INTER_AREA), (cx, cy + 40)


# ---------------------------------------------------------------- timing

def bump(t, start, length):
    """0 -> 1 -> 0 over [start, start + length], smooth."""
    u = (t - start) / length
    return math.sin(math.pi * u) ** 2 if 0 <= u <= 1 else 0.0


def ramp(t, start, length):
    """0 before start, 1 after start + length, smooth in between."""
    u = min(1.0, max(0.0, (t - start) / length))
    return u * u * (3 - 2 * u)


def hold(t, start, end, fade=0.2):
    """1 between start and end, easing in and out over `fade` at each end."""
    return ramp(t, start, fade) * (1 - ramp(t, end - fade, fade))


def settle(t, start, freq=3.2, decay=5.0):
    """A wobble that starts at `start` with a kick and dies away: for things that land."""
    u = t - start
    return math.exp(-decay * u) * math.sin(2 * math.pi * freq * u) if u >= 0 else 0.0


def kick(t, start, decay=6.0):
    """1 at `start`, dying away after it; 0 before."""
    return math.exp(-decay * (t - start)) if t >= start else 0.0


def blink(t, *starts):
    """How far the lids are down for blinks that start at the times given."""
    for s in starts:
        u = (t - s) / 0.24
        if 0 <= u < 1:
            return (0.5, 1.0, 1.0, 0.5)[int(u * 4)]
    return 0.0


def lids(upper=0.0, lower=0.0):
    return ((upper, lower), (upper, lower))


OPEN, SHUT, HAPPY = lids(), lids(1, 0), lids(0, 1)
HAND = {"L": (66, 722), "R": (690, 722)}                # the palm of each hand
EAR_TIP = (384, 150)
HIP = (366, 640)                                        # the hem of its fur swings after this point of its body


def neat(pose):
    """A pose with its numbers rounded, so that two moments that look the same are the
    same, and the app is given one frame for them, not two."""
    out = {}
    for key, value in pose.items():
        if key == "eyes":
            out[key] = tuple(tuple(round(float(v) * 10) / 10 for v in eye) for eye in value)
        elif key in ("fx", "in_mouth"):
            if value:
                out[key] = [(n, round(float(x), 1), round(float(y), 1), {k: (round(float(v), 3) if isinstance(v, float) else v) for k, v in o.items()})
                            for n, x, y, o in value]
        elif key == "front":
            out[key] = tuple(bool(v) for v in value)
        elif isinstance(value, (tuple, list)):
            out[key] = tuple(round(float(v), 2) for v in value)
        elif isinstance(value, (int, float)):
            out[key] = round(float(value), 3)
        else:
            out[key] = value
    return out


def springs(rig, poses, fps, loop):
    """Adds what trails after it to each pose: its ears bend back as its head moves and
    splay as it lands, and the hem of its fur swings. Each is a weight on a spring, pulled
    by how the head (or the hips) is speeding up."""
    n = len(poses)
    if n < 3:
        return poses
    top = np.array([rig.place(EAR_TIP, "head", **p) for p in poses])
    hip = np.array([rig.place(HIP, "body", **p) for p in poses])

    def accel(points):
        if loop:
            return (np.roll(points, -1, axis=0) - 2 * points + np.roll(points, 1, axis=0)) * fps * fps
        a = np.zeros_like(points)
        a[1:-1] = (points[2:] - 2 * points[1:-1] + points[:-2]) * fps * fps
        return a
    a_top, a_hip = accel(top), accel(hip)
    sub = 6
    dt = 1.0 / (fps * sub)

    def run(drive, freq, damp, give):
        w = 2 * math.pi * freq
        x = v = 0.0
        out = np.zeros(n)
        for lap in range(3 if loop else 1):
            for i in range(n):
                for _ in range(sub):
                    v += (-w * w * x - 2 * damp * w * v - give * w * w * drive[i]) * dt
                    x += v * dt
                out[i] = x
        return out
    sway = np.clip(run(a_top[:, 0], 3.0, 0.24, 0.0030), -30, 30)
    splay = np.clip(run(-a_top[:, 1], 3.4, 0.30, 0.0016), -22, 26)
    hem = np.clip(run(a_hip[:, 0], 2.1, 0.22, 0.0125), -40, 40)
    done = []
    for p, s, o, h in zip(poses, sway, splay, hem):
        still = p.get("still", 0.0)
        e = p.get("ears", (0.0, 0.0))
        q = dict(p)
        q.pop("still", None)

        def snap(v):
            v = round(v * (1 - still) * 2) / 2
            return 0.0 if abs(v) < 1.0 else v
        q["ears"] = (e[0] + snap(s - o), e[1] + snap(s + o))
        q["hem"] = p.get("hem", 0.0) + snap(h)
        done.append(q)
    return done


# ---------------------------------------------------------------- the clips
#
# Each is given the time in seconds and returns a pose: only what differs from standing
# still as in the picture. What a pose can set is listed in the README beside this file.

def idle(rig, t):
    """Standing about, which the app breathes for it. It blinks, looks one way and the
    other, flicks an ear; its tummy rumbles and it gives it a pat; and it has a great yawn."""
    p = dict(eyes=lids(blink(t, 1.5, 5.7, 14.6, 16.4)))
    # A look to one side, then the other.
    left, right = hold(t, 2.4, 3.3, 0.22), hold(t, 3.35, 4.5, 0.22)
    p["look"] = (8 * (right - left), 0)
    p["head"] = 2.5 * (right - left)
    # An ear flicks, twice.
    p["ears"] = (0, -17 * bump(t, 4.95, 0.17) - 12 * bump(t, 5.17, 0.17))

    # Its tummy rumbles: it looks down at it, pats it, and is pleased.
    r0 = 6.9
    if r0 <= t < r0 + 3.0:
        u = t - r0
        rumble = math.sin(2 * math.pi * 8 * u) * hold(u, 0.0, 0.8, 0.15)
        down = hold(u, 0.1, 1.25, 0.2)
        pat = hold(u, 1.05, 2.5, 0.22)
        taps = max(0.0, math.sin(2 * math.pi * 2.5 * (u - 1.3))) ** 2 * hold(u, 1.25, 2.25, 0.1)
        p.update(belly=-0.16 * rumble + 0.3 * taps, dx=1.5 * rumble, look=(0, 7 * down), head_dy=3 * down,
                 eyes=lids(0.3 * down * (1 - pat)) if pat < 0.6 else HAPPY, front=(False, False))
        if pat > 0:
            p.update(reach=(math.copysign(max(abs(1 - 2 * pat), 0.3), 1 - 2 * pat), 1), arm=(44 * pat - 16 * taps * pat, 0), stretch=(1 - 0.16 * pat, 1), head=2 * pat)

    # A yawn: its mouth opens as wide as it goes, its eyes screw shut and it stretches.
    y0 = 10.6
    if y0 <= t < y0 + 3.4:
        u = t - y0
        wide = ramp(u, 0.0, 0.7) * (1 - ramp(u, 1.55, 0.5))
        reach = ramp(u, 0.15, 0.6) * (1 - ramp(u, 1.6, 0.55))
        smack = bump(u, 2.2, 0.22) + bump(u, 2.55, 0.22)
        drowsy = ramp(u, 0.1, 0.4) * (1 - ramp(u, 1.75, 0.35))
        p.update(mouth=0.95 * wide + 0.13 * smack, mouth_w=1.0 if u < 2.1 else 0.55, head=-3.5 * wide, head_dy=-7 * wide,
                 squash=-0.035 * reach, arm=(38 * reach, 38 * reach), ears=(-9 * wide, 9 * wide),
                 eyes=lids(max(drowsy, 0.35 * hold(u, 1.9, 3.1, 0.25))))
    return p


def walk(rig, t):
    """One stride (two steps) of a waddle. With a walk clip the app adds no motion of its
    own, so the rock and the bob are drawn in: it tips from foot to foot, picking each one
    up as its weight comes off it, its head staying more upright than the rest of it and
    its arms out for balance. It looks where it is going."""
    p = 2 * math.pi * t / 0.8
    s, c = math.sin(p), math.cos(p)
    up_l, up_r = max(0.0, s) ** 1.2, max(0.0, -s) ** 1.2
    return dict(lean=5.2 * s + 1.0, dy=-7 * abs(s) + 3.5, squash=0.022 * c * c, lift=(24 * up_l, 24 * up_r),
                tip=(-11 * up_l, 11 * up_r), head=-3.4 * s, head_dy=2.5 * c * c, look=(5, 0),
                arm=(9 + 13 * up_l - 4 * up_r, 9 + 13 * up_r - 4 * up_l))


SITTING = dict(crouch=1.0, sit=1.0, squash=0.06, head_dy=3)


def sit(rig, t):
    """Sat down with its feet out in front of it, soles towards us. It blinks, wiggles its
    toes, looks about, and gives a contented sigh."""
    p = dict(SITTING, eyes=lids(blink(t, 1.2, 4.0, 8.3)))
    wig = hold(t, 2.0, 3.4, 0.2)
    p["soles"] = (9 * math.sin(2 * math.pi * 2.2 * t) * wig, 9 * math.sin(2 * math.pi * 2.2 * t + 2.1) * wig)
    left, right = hold(t, 4.6, 5.4, 0.22), hold(t, 5.45, 6.4, 0.22)
    p["look"] = (7 * (right - left), 2 * wig)
    p["head"] = 2.5 * (right - left)
    sigh = hold(t, 6.9, 8.1, 0.3)
    if sigh > 0:
        p.update(eyes=HAPPY if sigh > 0.5 else lids(0, 0.5), head=3 * sigh, squash=0.06 + 0.02 * sigh, mouth=0.10 * sigh, mouth_w=0.5,
                 arm=(6 * sigh, 6 * sigh))
    return p


def sleep(rig, t):
    """Asleep sitting up, its head sunk and its ears gone soft. It breathes slowly, its
    mouth a little open, and a bubble at the corner of it grows as it breathes out and
    shrinks as it breathes in. The app adds the Zs."""
    breath = 0.5 - 0.5 * math.cos(2 * math.pi * t / 3.6)       # 0 breathed in, 1 breathed out
    p = dict(SITTING, eyes=SHUT, head=5.5, head_dy=11 + 3 * breath, head_dx=3, squash=0.07 + 0.016 * breath, belly=0.10 * breath,
             mouth=0.10 + 0.06 * breath, mouth_w=0.42, arm=(3 * breath, 3 * breath), still=1.0,
             ears=(-13 - 3 * breath, 15 + 3 * breath - 9 * bump(t, 1.9, 0.2)))
    x, y = rig.place((252, 452), "head", **p)
    size = 0.22 + 0.42 * breath
    p["fx"] = [("bubble", x - 30 * size, y + 4 - 26 * size, dict(scale=size))]
    return p


def bop(rig, t):
    """What it does during the built-in dance moves, which add their own bounces, leans and
    spins: two beats. Its arms pump up on each beat, its head rocks from side to side and
    its belly bounces; it beams on one beat and looks about on the next."""
    b = t / 0.5
    hit = math.exp(-5.0 * (b % 1.0))
    side = 1 if int(b) % 2 == 0 else -1
    return dict(arm=(18 + 34 * hit, 18 + 34 * hit) if side > 0 else (14 + 40 * hit, 22 + 12 * hit), head=4.5 * side * (0.3 + 0.7 * hit),
                head_dy=4 * hit, belly=-0.22 * hit * math.cos(2 * math.pi * 2 * (b % 1.0)), eyes=HAPPY if side > 0 else OPEN,
                mouth=(0.42 if side > 0 else 0.16) * (0.4 + 0.6 * hit), look=(0, 0) if side > 0 else (4, -2))


def belly_drum(rig, t):
    """Eight beats. It drums on its belly, one hand and then the other, the belly bouncing
    back from each smack; the drumming doubles into a roll; then it smacks both hands down
    at once and jumps for joy, arms up, in a burst of stars. Clip dances get no motion from
    the app, so the bounces and the jump are drawn in."""
    b = t / 0.5
    hits = [(0.5 * k, "LR"[k % 2]) for k in range(1, 8)] + [(4 + 0.25 * k, "LR"[k % 2]) for k in range(8)] + [(6.0, "L"), (6.0, "R")]
    jump0, land = 6.25, 7.25
    front = ramp(b, 0.0, 0.4) * (1 - ramp(b, 6.05, 0.22))      # arms brought round to its front
    p = dict(front=(False, False))
    arm, reach, stretch = [0.0, 0.0], [1.0, 1.0], [1.0, 1.0]
    belly, fx = 0.0, []
    for i, side in enumerate("LR"):
        mine = [h for h, s in hits if s == side]
        before = max([h for h in mine if h <= b], default=None)
        after = min([h for h in mine if h > b], default=None)
        up = 0.0                                            # how far the hand is off the belly
        if after is not None:
            start = before if before is not None else after - 1.0
            u = (b - start) / (after - start)
            up = math.sin(math.pi * min(1.0, u)) ** 0.7 * (1.0 if after - start > 0.6 else 0.62)
        elif before is not None:
            up = min(1.0, (b - before) * 3)
        reach[i] = 1 - 2 * front
        reach[i] = math.copysign(max(abs(reach[i]), 0.3), reach[i])       # never edge on
        arm[i] = front * (37 + 44 * up)
        stretch[i] = 1 - 0.15 * front
        for h in mine:
            if h <= b:
                age = (b - h) * 0.5
                strength = 1.0 if h == 6.0 else (0.55 if h < 4 else 0.4)
                belly += strength * math.exp(-11 * age) * math.cos(2 * math.pi * 5.5 * age)
                if age < 0.13:
                    hx, hy = rig.place((BELLY[0] + (-34 if side == "L" else 40), BELLY[1] + 8), "body", **p)
                    k = age / 0.13
                    fx.append(("pom", hx, hy, dict(scale=(0.55 + 0.6 * k) * (1.35 if h == 6.0 else 1), alpha=1 - k * k, rot=30.0 * i + 22.0 * h)))
    beat = math.exp(-5.5 * (b % 1.0)) if b < 6 else 0.0
    roll = hold(b, 4.0, 6.0, 0.3)
    p.update(squash=0.035 * beat + 0.05 * roll * ramp(b, 4.0, 2.0), head_dy=5 * beat, head=3.2 * (1 if int(b) % 2 == 0 else -1) * (0.3 + 0.7 * beat) * (1 - roll),
             eyes=HAPPY, mouth=0.22 + 0.26 * beat + 0.25 * roll, dx=2.0 * roll * math.sin(2 * math.pi * 8 * t))
    if b >= jump0:
        # The jump, the landing and getting its breath back.
        u = (b - jump0) / (land - jump0)
        air = math.sin(math.pi * u) if u < 1 else 0.0
        down = kick(b, land, 5.0)
        up = ramp(b, jump0 - 0.1, 0.35) * (1 - ramp(b, land + 0.05, 0.6))
        arm = [104 * up, 104 * up]
        reach, stretch = [1.0, 1.0], [1.0, 1.0]
        p.update(dy=-118 * air, squash=-0.06 * air + 0.13 * down * math.cos(2 * math.pi * 1.6 * (b - land)), lift=(-12 * air, -12 * air),
                 tip=(-9 * air, 9 * air), mouth=0.85 * up + 0.12 * (1 - up) * (b < 7.7), head_dy=-5 * air + 7 * down, head=0.0, dx=0.0,
                 eyes=HAPPY if b < 7.72 else lids(blink(b, 7.72)))
        if u < 1.25:
            cx, cy = rig.place((384, 300), "head", **p)
            for k in range(9):
                rnd = random.Random(40 + k)
                a = 2 * math.pi * k / 9 + 0.3
                far = (150 + 230 * min(1.0, u * 1.1) ** 0.6) * rnd.uniform(0.8, 1.15)
                fx.append(("star", cx + far * math.cos(a) * 1.15, cy + far * math.sin(a) * 0.9 + 60 * u * u,
                           dict(scale=rnd.uniform(0.5, 0.95) * (1 - 0.5 * u), alpha=min(1.0, 2.6 * (1.25 - u)), rot=40 * u + 20 * k, back=k % 3 == 0)))
        if 0 <= b - land < 0.5:
            k = (b - land) / 0.5
            fx += [("dust", to_canvas(FEET_X - 190 - 70 * k, FLOOR - 18 - 14 * k)[0], to_canvas(0, FLOOR - 18 - 14 * k)[1], dict(scale=0.5 + 0.5 * k, alpha=0.9 * (1 - k))),
                   ("dust", to_canvas(FEET_X + 190 + 70 * k, FLOOR - 18 - 14 * k)[0], to_canvas(0, FLOOR - 18 - 14 * k)[1], dict(scale=0.5 + 0.5 * k, alpha=0.9 * (1 - k), wide=-1.0))]
    p.update(arm=tuple(arm), reach=tuple(reach), stretch=tuple(stretch), belly=belly, fx=fx)
    return p


def metronome(rig, t):
    """Eight beats. It holds both arms up and wags them from side to side, tick, tock, its
    head and eyes going with them, while a light gathers at each hand; then it throws them
    up and the light goes off in a flash and a ring of stars."""
    b = t / 0.5
    up = ramp(b, 0.0, 0.8) * (1 - ramp(b, 7.05, 0.7))
    go = 6.0

    def tick(b):
        if b < 1:
            return 0.0
        k = int(b - 1)
        u = b - 1 - k
        new = 1.0 if k % 2 == 0 else -1.0
        old = 0.0 if k == 0 else -new
        if b >= go:
            new, u = 0.0, (b - go) / 0.3
        e = min(1.0, u / 0.42)
        e = 1 + 1.9 * (e - 1) ** 3 + 0.9 * (e - 1) ** 2            # in fast, a little past, and back
        return old + (new - old) * e
    s = tick(b)
    burst = b - go
    throw = hold(b, go, 7.0, 0.25) if b >= go else 0.0
    hop = math.sin(math.pi * min(1.0, max(0.0, (b - go - 0.1) / 0.9)))
    p = dict(arm=(92 * up + 20 * s * up + 10 * throw, 92 * up - 20 * s * up + 10 * throw), head=5.5 * s * up, look=(6.5 * s * up, -3 * up * (1 - throw)),
             lean=2.4 * s * up, head_dy=-3 * throw, dy=-46 * hop, squash=0.03 * abs(s) * up * (b < go) - 0.04 * hop + 0.09 * kick(b, go + 1.0, 6.0),
             lift=(-8 * hop, -8 * hop), mouth=0.2 * up * (b < go) + 0.8 * throw, mouth_w=0.7 if b < go else 1.0,
             eyes=HAPPY if throw > 0.4 else lids(blink(b, 7.5)), flash=0.55 * kick(b, go + 0.12, 9.0) if b >= go + 0.12 else 0.0)
    fx = []
    charge = min(1.0, max(0.0, (b - 0.8) / 5.0))
    tips = [rig.place(ARM_TIP[side], "arm_" + side.lower(), **p) for side in "LR"]
    if 0.8 < b < go + 0.25:
        fade = 1 - ramp(b, go + 0.05, 0.2)
        for k, (x, y) in enumerate(tips):
            fx.append(("glow", x, y - 6, dict(scale=(0.55 + 1.0 * charge) * (1 + 0.08 * math.sin(2 * math.pi * 3 * t + k)), alpha=fade, back=True)))
            fx.append(("star", x, y - 6, dict(scale=0.45 + 0.6 * charge, rot=150 * t + 45 * k, alpha=fade)))
            # A twinkle or two left behind where the hand has been.
            for j in range(2):
                age = (t * 5 + 0.5 * j + 0.3 * k) % 1.0
                rnd = random.Random(int(t * 5 + 0.5 * j + 0.3 * k) * 7 + j + 3 * k)
                fx.append(("star", x - 30 * s * age + rnd.uniform(-34, 34), y - 10 + 80 * age + rnd.uniform(-20, 20),
                           dict(scale=0.4 * (1 - age) * (0.5 + charge), rot=rnd.uniform(0, 90), alpha=fade * (1 - age))))
    if burst >= 0.12:
        u = (burst - 0.12) / 1.4
        if u < 1:
            cx, cy = rig.place((384, 110), "head", **p)
            fx.append(("glow", cx, cy, dict(scale=3.0 * (1 - u) + 0.6, alpha=(1 - u) ** 2, back=True)))
            for k in range(12):
                rnd = random.Random(900 + k)
                a = 2 * math.pi * k / 12 + 0.2
                far = (70 + 330 * u ** 0.55) * rnd.uniform(0.75, 1.1)
                fx.append(("star", cx + far * math.cos(a) * 1.25, cy + far * math.sin(a) * 0.72 + 110 * u * u,
                           dict(scale=rnd.uniform(0.6, 1.1) * (1 - 0.55 * u), rot=rnd.uniform(0, 90) + 120 * u, alpha=min(1.0, 3 * (1 - u)), back=k % 3 == 0)))
    p["fx"] = fx
    return p


def apple_toss(rig, t):
    """Eight beats. It takes an apple out from under its fur, tosses it from hand to hand
    over its head, its eyes on it all the way, then throws it high, opens its mouth as wide
    as it goes and catches it; a munch, a gulp, and it is delighted."""
    b = t / 0.5
    # When the apple leaves a hand and when it lands, and whose hands (M is its mouth).
    flights = [(1.0, 2.5, "L", "R"), (3.0, 4.5, "R", "L"), (5.0, 6.7, "L", "M")]
    p = dict(front=(False, False))
    arm = [0.0, 0.0]
    hold_l = ramp(b, 0.25, 0.5)                              # the apple coming out from under its fur
    for i, side in enumerate("LR"):
        raised = 24.0 * ramp(b, 0.2, 0.6) * (1 - ramp(b, 5.3 if side == "L" else 4.6, 0.6))
        for start, end, src, dst in flights:
            if src == side:
                raised += -14 * bump(b, start - 0.42, 0.42) + 36 * bump(b, start - 0.1, 0.5)      # a dip, and the throw
            if dst == side:
                raised += -15 * bump(b, end - 0.05, 0.5)                                            # the catch gives
        arm[i] = raised
    p["arm"] = tuple(arm)
    gape = hold(b, 5.75, 6.85, 0.3)                           # mouth open for the catch
    chew = b - 6.85
    p.update(mouth=0.98 * gape, head=-2.5 * gape, head_dy=-6 * gape, squash=-0.02 * gape)
    apple = None
    for start, end, src, dst in flights:
        if start <= b < end:
            u = (b - start) / (end - start)
            x0, y0 = rig.place(HAND[src], "arm_" + src.lower(), **p)
            if dst == "M":
                x1, y1 = rig.place((MOUTH_MID + 6, 428), "head", **p)
                rise = 800.0
            else:
                x1, y1 = rig.place(HAND[dst], "arm_" + dst.lower(), **p)
                y1 -= 44
                rise = 720.0
            y0 -= 44
            x = x0 + (x1 - x0) * u
            y = y0 + (y1 - y0) * u - rise * 4 * u * (1 - u)
            apple = (x, y, 360 * u * (1 if dst == "R" else -1) * (1.5 if dst == "M" else 1))
    if apple is None and b < 6.7:
        # In a hand: whichever caught it last.
        side = "L"
        for start, end, src, dst in flights:
            if b >= end and dst in "LR":
                side = dst
        x, y = rig.place(HAND[side], "arm_" + side.lower(), **p)
        if b < 1.0:
            apple = (x + 60 * (1 - hold_l), y - 44 + 70 * (1 - hold_l), -40 * (1 - hold_l), hold_l)
        else:
            apple = (x, y - 44, 0.0)
    fx = []
    if apple is not None:
        ax, ay, rot = apple[:3]
        size = apple[3] if len(apple) > 3 else 1.0
        hx, hy = rig.place((384, 330), "head", **p)
        dx, dy = ax - hx, ay - hy
        far = math.hypot(dx, dy) + 1e-6
        p["look"] = (8 * dx / far * min(1.0, far / 200), 7 * dy / far * min(1.0, far / 200))
        p["head"] = p.get("head", 0.0) + 4.0 * dx / far * min(1.0, far / 300)
        if size > 0.05:
            fx.append(("apple", ax, ay, dict(rot=rot, scale=0.92 * size, back=b < 0.75)))
        p["eyes"] = lids(0, 0.25 * gape)
    if 6.7 <= b < 6.85:
        p["in_mouth"] = [("apple", MOUTH_MID + 6, 428 + 30 * (b - 6.7) / 0.15, dict(scale=0.92))]
        p["eyes"] = lids(0, 0.3)
    if chew >= 0:
        # Munching: its cheeks full, its jaw going; then a gulp that shows in its belly.
        munch = max(0.0, math.sin(2 * math.pi * 2.0 * chew)) * (chew < 0.75)
        gulp = bump(chew, 0.72, 0.3)
        p.update(mouth=0.16 * munch, mouth_w=0.8, head_squash=0.05 * (1 - ramp(chew, 0.6, 0.25)) + 0.03 * munch, eyes=HAPPY,
                 head_dy=5 * gulp + 2 * munch, belly=-0.5 * bump(chew, 0.8, 0.3), arm=(arm[0] + 22 * bump(chew, 0.75, 0.4), arm[1] + 22 * bump(chew, 0.75, 0.4)),
                 squash=0.03 * gulp, look=(0, 0))
        mx, my = rig.place((MOUTH_MID, 440), "head", **p)
        for k in range(5):
            rnd = random.Random(60 + k)
            age = chew / 0.7
            if age < 1 and chew > 0.02:
                fx.append(("crumb", mx + rnd.uniform(-150, 150) * age ** 0.6, my + 10 + rnd.uniform(-70, -10) * age + 260 * age * age,
                           dict(scale=rnd.uniform(0.7, 1.3), rot=rnd.uniform(0, 180) + 300 * age, alpha=1 - age ** 3)))
        if chew > 0.85:
            p["eyes"] = lids(blink(chew, 0.9))
    p["fx"] = fx
    return p


def nod_off(rig, t):
    """An action, seven seconds. It yawns, its eyelids sink, its head nods and it goes
    to sleep where it stands, tipping slowly over with a bubble growing at its mouth. The
    bubble bursts, it starts awake, shakes its head, and looks pleased with itself. It
    starts and ends standing as in the idle clip."""
    wake = 4.75
    yawn = ramp(t, 0.1, 0.6) * (1 - ramp(t, 1.25, 0.45))
    p = dict(mouth=0.95 * yawn, head=-3.0 * yawn, head_dy=-6 * yawn, arm=(46 * hold(t, 0.2, 1.6, 0.4), 46 * hold(t, 0.2, 1.6, 0.4)),
             squash=-0.03 * yawn, eyes=lids(ramp(t, 0.15, 0.35) * (1 - ramp(t, 1.35, 0.3))))
    if 1.6 <= t < wake:
        # Dropping off: each nod goes lower and the lids come back up less.
        u = t - 1.6
        nod = 0.5 - 0.5 * math.cos(2 * math.pi * u / 0.9) if u < 1.8 else 0.0
        deep = ramp(u, 0.0, 1.8)
        asleep = ramp(u, 1.7, 0.35)
        lid = min(1.0, 0.25 + 0.5 * deep + 0.45 * nod * (1 - asleep) + asleep)
        breath = 0.5 - 0.5 * math.cos(2 * math.pi * (u - 1.9) / 1.3) if u > 1.9 else 0.0
        p = dict(eyes=lids(lid), head=2.0 * deep + 5.5 * asleep + 3.0 * nod * deep, head_dy=7 * deep * nod + 12 * asleep + 2 * breath,
                 lean=1.2 * math.sin(2 * math.pi * u / 2.6) * (1 - asleep) + 5.5 * ramp(u, 1.9, 1.2) ** 2, squash=0.02 * asleep + 0.012 * breath,
                 mouth=0.11 * asleep + 0.05 * breath, mouth_w=0.42, ears=(-11 * asleep, 12 * asleep))
        if asleep > 0.5:
            x, y = rig.place((252, 452), "head", **p)
            size = 0.2 + 0.62 * ramp(u, 2.0, 1.1)
            p["fx"] = [("bubble", x - 30 * size, y + 4 - 26 * size, dict(scale=size * (1 + 0.04 * math.sin(2 * math.pi * 3 * u))))]
    elif t >= wake:
        # Pop! Wide awake, a hop, a shake of the head, and a sheepish grin.
        u = t - wake
        hop = math.sin(math.pi * min(1.0, u / 0.36))
        shake = 8 * math.sin(2 * math.pi * 5 * (u - 0.75)) * hold(u, 0.72, 1.35, 0.12)
        grin = hold(u, 1.4, 2.1, 0.2)
        startled = u < 0.72
        p = dict(dy=-52 * hop, squash=-0.05 * hop + 0.09 * kick(u, 0.36, 7.0), lift=(-10 * hop, -10 * hop), tip=(-8 * hop, 8 * hop),
                 lean=5.5 * (1 - ramp(u, 0.0, 0.16)), arm=(58 * (1 - ramp(u, 0.25, 0.5)), 58 * (1 - ramp(u, 0.25, 0.5))) if u < 0.9 else (0, 0),
                 pupil=0.62 if startled else 1.0, mouth=0.5 * (1 - ramp(u, 0.45, 0.25)) + 0.2 * grin, mouth_w=0.36 if u < 0.8 else 0.75,
                 head=shake + 3 * grin, eyes=HAPPY if grin > 0.5 else lids(blink(u, 1.3) if not startled else 0.0),
                 head_dy=-4 * hop)
        if u < 0.3:
            x, y = rig.place((222, 430), "head", lean=5.5, head=7.5, head_dy=12)
            k = u / 0.3
            p["fx"] = [("pom", x - 18, y - 18, dict(scale=0.5 + 0.8 * k, alpha=1 - k * k, rot=15.0))]
    return p


def dangle(rig, t):
    """Picked up: it hangs there stretched, eyes wide and its mouth a little "o", arms out
    and waving, its feet paddling and its fur swinging."""
    p = 2 * math.pi * t / 0.8
    s = math.sin(p)
    return dict(pupil=0.72, mouth=0.42, mouth_w=0.34, squash=-0.05, lift=(-14 + 9 * s, -14 - 9 * s), tip=(-10 * s - 5, -10 * s + 5),
                arm=(50 + 16 * math.sin(p + 0.6), 50 + 16 * math.sin(p + 2.4)), head=3.2 * math.sin(p + 1.2), look=(0, 5),
                hem=10 * math.sin(p + 0.4), ears=(-6 + 5 * math.sin(2 * p), 6 + 5 * math.sin(2 * p + 1)), still=1.0)


def falling(rig, t):
    """Dropping through the air: arms flung up and fluttering, mouth wide open, its ears
    and the hem of its fur streaming, feet kicking."""
    p = 2 * math.pi * t / 0.3
    s = math.sin(p)
    return dict(pupil=0.6, mouth=0.9, squash=-0.085, arm=(98 + 9 * s, 98 - 9 * s), lift=(8 + 7 * s, 8 - 7 * s), tip=(-12, 12), spread=4,
                head=1.5 * s, head_dy=-5, look=(0, 4), ears=(-12 + 6 * s, 12 + 6 * math.sin(p + 1.3)), hem=5 * s, eyes=lids(0, 0), still=1.0)


CLIPS = {
    # key: (file, menu name or None, the clip, how long it is in seconds, frames a second, does it repeat)
    "idle": ("idle.webp", None, idle, 17.0, 10, True),
    "walk": ("walk.webp", None, walk, 0.8, 20, True),
    "sit": ("sit.webp", None, sit, 9.0, 12, True),
    "sleep": ("sleep.webp", None, sleep, 3.6, 10, True),
    "dance": ("dance.webp", "Tummy Bop", bop, 1.0, 20, True),
    "dance_belly_drum": ("dance_belly_drum.webp", "Belly Drum", belly_drum, 4.0, 20, True),
    "dance_metronome": ("dance_metronome.webp", "Metronome", metronome, 4.0, 20, True),
    "dance_apple_toss": ("dance_apple_toss.webp", "Apple Toss", apple_toss, 4.0, 20, True),
    "action_nod_off": ("action_nod_off.webp", "Nod Off", nod_off, 7.0, 14, False),
    "drag": ("drag.webp", None, dangle, 0.8, 15, True),
    "fall": ("fall.webp", None, falling, 0.3, 20, True),
}

SHOWCASE = [
    # The picture in the README (docs/munchlax.png): name, clip, the moment shown (s).
    ("Idle", "idle", 0.0),
    ("Walking", "walk", 0.2),
    ("Tummy Bop (every move)", "dance", 0.05),
    ("Belly Drum", "dance_belly_drum", 0.78),
    ("Metronome", "dance_metronome", 2.2),
    ("Apple Toss", "dance_apple_toss", 3.2),
    ("Nod Off", "action_nod_off", 4.5),
    ("Sitting", "sit", 2.5),
    ("Napping", "sleep", 1.8),
]
QUALITY = 92                                # of the saved WebP's colours; how see-through each pixel is, is kept exact

RIG = None


def render(spec):
    return to_image(RIG.pose(**spec))


def render_all(specs):
    """Draws every frame, on all the processor's cores where the system can fork."""
    try:
        ctx = multiprocessing.get_context("fork")
    except ValueError:                                      # Windows: one at a time
        return [render(spec) for spec in specs]
    with ctx.Pool() as pool:
        return pool.map(render, specs, chunksize=2)


def frames_of(rig, key):
    """A clip as a list of (pose, milliseconds): sampled, given its springs, and with
    moments that are the same run together."""
    _, _, clip, seconds, fps, loop = CLIPS[key]
    count = max(1, int(round(seconds * fps)))
    poses = [neat(clip(rig, i / fps)) for i in range(count)]
    poses = [neat(p) for p in springs(rig, poses, fps, loop)]
    if not loop:
        # An action ends standing exactly as the idle clip begins, so that nothing jumps
        # when the app goes back to that.
        poses[-1] = neat(springs(rig, [{}] * 3, fps, False)[0])
    frames = []
    for pose in poses:
        if frames and frames[-1][0] == pose:
            frames[-1][1] += 1000.0 / fps
        else:
            frames.append([pose, 1000.0 / fps])
    return frames


def save_parts(rig):
    """The puppet's pieces pulled apart on one page, to check the cuts."""
    page = np.zeros((H, W, 4), np.float32)
    for layer, (dx, dy) in ((rig.foot["L"], (-40, 150)), (rig.foot["R"], (40, 150)), (rig.torso, (0, 40)),
                            (rig.arm_strip["L"], (-170, 40)), (rig.arm["L"], (-170, 40)),
                            (rig.arm_strip["R"], (170, 40)), (rig.arm["R"], (170, 40)),
                            (rig.head_layer(), (0, -130)), (rig.sole["L"][0], (-260, -560)), (rig.sole["R"][0], (-420, -560))):
        page = over(transform(layer, about(0, 0, dx=dx, dy=dy)), page)
    for k, name in enumerate(("apple", "apple1", "apple2", "apple3", "star", "glow", "dust", "bubble", "pom", "heart", "crumb")):
        put(page, name, 660 + 150 * (k % 3), 120 + 150 * (k // 3))
    back = np.zeros((H, W, 4), np.float32)
    back[...] = (0.55, 0.75, 0.45, 1.0)
    to_image(over(page, back), 0.8).save(HERE / "parts.png")
    print("parts.png")


def check(rig):
    """Standing still it should be the picture: how far any pixel of it is from that."""
    base, img = rig.base, rig.pose()
    inside = base[..., 3] > 0.99
    colour = np.abs(img[..., :3] - base[..., :3]).max(axis=2)
    print(f"colour, inside the figure: worst {colour[inside].max() * 255:.0f} of 255, "
          f"{(colour[inside] > 6 / 255).mean() * 100:.2f}% of its pixels more than 6 out")
    edge = np.abs(img[..., 3] - base[..., 3])
    print(f"how see-through: {(edge > 0.25).sum()} pixels more than a quarter out, the worst {edge.max() * 255:.0f} of 255")


def showcase(rig, path, tall=330):
    """Draws the picture of it in the README: a moment from each of several clips side by
    side on a floor, each named underneath, like the pictures of the other characters."""
    standing = np.nonzero(rig.pose()[..., 3].any(axis=1) > 0)[0]
    scale = tall / (standing.max() - standing.min() + 1)
    height = 620
    floor = height - 104
    shots = []
    for label, key, moment in SHOWCASE:
        frames = frames_of(rig, key)
        at, pose = 0.0, frames[-1][0]
        for spec, ms in frames:
            if at + ms / 1000.0 > moment:
                pose = spec
                break
            at += ms / 1000.0
        frame = to_image(rig.pose(**pose), scale)
        shots.append((label, frame, frame.getbbox()))
    feet_x, feet_y = to_canvas(*rig.feet)[0] * scale, to_canvas(*rig.feet)[1] * scale
    widths = [int(max(206, box[2] - box[0] + 34, 2 * abs(feet_x - (box[0] + box[2]) / 2) + 196)) for _, _, box in shots]
    page = Image.new("RGBA", (sum(widths), height))
    top, bottom = np.array((27, 29, 58)), np.array((46, 42, 92))
    shade = np.linspace(0.0, 1.0, height)[:, None, None]
    page.paste(Image.fromarray((top + (bottom - top) * shade).repeat(page.width, axis=1).astype(np.uint8), "RGB"))
    font = None
    for name in ("/usr/share/fonts/opentype/inter/Inter-Regular.otf", "Inter-Regular.otf",
                 "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "DejaVuSans.ttf", "Arial.ttf"):
        try:
            font = ImageFont.truetype(name, 18)
            break
        except OSError:
            continue
    font = font or ImageFont.load_default(18)
    x = 0
    for (label, frame, box), width in zip(shots, widths):
        left = x + (width - (box[2] - box[0])) // 2 - box[0]
        under = left + feet_x
        shadow = Image.new("RGBA", (width * 3, 120 * 3))
        ImageDraw.Draw(shadow).ellipse(((under - x - 105) * 3, (60 - 19) * 3, (under - x + 105) * 3, (60 + 19) * 3), fill=(14, 12, 34, 150))
        page.alpha_composite(shadow.resize((width, 120), Image.LANCZOS), (x, floor - 60))
        page.alpha_composite(frame, (int(round(left)), int(round(floor - feet_y))))
        ImageDraw.Draw(page).text((x + 20, height - 40), label, font=font, fill=(255, 255, 255, 255))
        x += width
    page.convert("RGB").save(path, optimize=True)
    print(f"{path}: {page.width}x{page.height}")


def main():
    global RIG
    cv2.setNumThreads(1)                                    # the frames are spread over cores instead
    RIG = rig = Rig()
    args = sys.argv[1:]
    only = [a for a in args if not a.startswith("--")]
    for name in only:
        if name not in CLIPS:
            sys.exit(f"no clip called {name}; there are: {', '.join(CLIPS)}")
    if "--parts" in args:
        return save_parts(rig)
    if "--check" in args:
        return check(rig)
    if "--showcase" in args:
        return showcase(rig, PACK.parent.parent / "docs" / "munchlax.png")

    old = json.loads((PACK / "character.json").read_text()) if (PACK / "character.json").exists() else {}
    manifest = {"name": "Munchlax", "height": old.get("height", HEIGHT), "facing": "right", "removeBackground": False, "clips": {}}
    standing = render({})
    box = standing.getbbox()
    stands = box[3] - box[1]
    sheet_rows = []
    for key, (file, name, _, seconds, fps, loop) in CLIPS.items():
        clip = {"file": file, "anchor": old.get("clips", {}).get(key, {}).get("anchor", rig.anchor)}
        if name:
            clip["name"] = name
        manifest["clips"][key] = clip
        if only and key not in only:
            continue
        frames = frames_of(rig, key)
        images = render_all([spec for spec, _ in frames])
        # Keep only the part of the canvas the clip uses: the app unpacks every pixel of
        # every frame, so empty margins would only cost memory.
        boxes = [im.getbbox() for im in images]
        x0, y0 = max(0, min(b[0] for b in boxes) - 2), max(0, min(b[1] for b in boxes) - 2)
        x1 = min(images[0].width, max(b[2] for b in boxes) + 2)
        y1 = min(images[0].height, max(b[3] for b in boxes) + 2)
        if x0 == 0 or y0 == 0 or x1 == images[0].width or y1 == images[0].height:
            print(f"  {key}: something reaches the edge of the canvas and may be cut off")
        images = [im.crop((x0, y0, x1, y1)) for im in images]
        clip["anchor"] = [round(rig.anchor[0] - x0, 1), round(rig.anchor[1] - y0, 1)]
        if key == "idle":
            # The app draws the idle clip `height` pixels tall, all of it: so that standing
            # still it is HEIGHT tall, the number has to allow for the stretch in its yawn.
            manifest["height"] = int(round(HEIGHT * (y1 - y0 - 4) / stands))
        # Nothing the app draws can go outside the mate's window: one of the idle clip's
        # heights to each side of the feet, and 1.8 of them above.
        reach = stands * manifest["height"] / HEIGHT
        ax, ay = clip["anchor"]
        if ax > reach or x1 - x0 - ax > reach or ay > 1.8 * reach:
            print(f"  {key}: goes outside the mate's window ({ax:.0f} left, {x1 - x0 - ax:.0f} right, {ay:.0f} up; "
                  f"there is {reach:.0f} each side and {1.8 * reach:.0f} up)")
        # Whole 10 ms steps (what most viewers keep), rounded on the running total so a
        # clip stays exactly as long as it should be: on the beat.
        ends = np.round(np.cumsum([ms for _, ms in frames]) / 10) * 10
        durations = [int(max(20, d)) for d in np.diff(np.concatenate([[0], ends]))]
        path = PACK / file
        if len(images) == 1:
            images[0].save(path, lossless=True)
        else:
            images[0].save(path, save_all=True, append_images=images[1:], duration=durations, loop=0,
                           lossless=False, quality=QUALITY, alpha_quality=100, method=4, minimize_size=False)
        sheet_rows.append((key, images))
        megabytes = len(images) * images[0].width * images[0].height * 4 / 1e6
        print(f"{file}: {len(images)} frames, {images[0].width}x{images[0].height}, {sum(durations) / 1000:.2f}s, "
              f"{path.stat().st_size // 1024} KB on disk, {megabytes:.0f} MB unpacked")

    (PACK / "character.json").write_text(json.dumps(manifest, indent=2) + "\n")

    if "--sheet" in args:
        cell = 170
        cols = 16
        rows = sum((min(len(im), 48) + cols - 1) // cols for _, im in sheet_rows)
        sheet = Image.new("RGBA", (cols * cell, rows * cell), (40, 44, 64, 255))
        r = 0
        for _, images in sheet_rows:
            pick = images if len(images) <= 48 else [images[int(i * len(images) / 48)] for i in range(48)]
            for i, im in enumerate(pick):
                thumb = im.copy()
                thumb.thumbnail((cell, cell), Image.LANCZOS)
                sheet.alpha_composite(thumb, ((i % cols) * cell + (cell - thumb.width) // 2,
                                              (r + i // cols) * cell + (cell - thumb.height) // 2))
            r += (len(pick) + cols - 1) // cols
        sheet.save(HERE / "sheet.png")
        print("sheet.png")


if __name__ == "__main__":
    main()
