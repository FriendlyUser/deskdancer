#!/usr/bin/env python3
"""Builds Frankie's animations from one cut-out drawing.

    python3 make_frames.py              # writes the clips and character.json into the pack
    python3 make_frames.py --sheet      # also saves sheet.png, every frame on one page
    python3 make_frames.py idle drag    # only rebuilds the clips named
    python3 make_frames.py --parts      # saves parts.png: the puppet's pieces pulled apart

It takes a minute or two for everything.

The drawing is treated as a puppet with a few working parts:

- Head. Everything above his collar (hair, face, ears and all four bolts) is one layer
  that tips and nods on his neck, and can come right off. Under it a neck is painted in.
- Face. Each eye can blink part way, close, smile (^ ^) or widen; the mouth can smile (as
  drawn), open in a laugh, make a small "o" or grit in a zigzag. Eyes and mouth are
  painted out with skin that blends in from all round their edge, then redrawn.
- Hair. A smooth warp stands it on end.
- Arms. The arm on our left hangs, and swings up from its shoulder. The waving arm on our
  right turns at its shoulder too, and its hand, with the ragged end of his shirt cuff,
  turns at the wrist. The side of his coat that the arms hid is drawn in, and the end of
  the sleeve under the hand.
- Boots. Each boot is its own layer behind the ragged ends of his trousers, so it can be
  picked up, tipped and set down, and the rest of him can sink over them to sit.
- Body. Lean, squash and hops, all about the point between the feet.
- Effects. Lightning, sparks, a flash that lights the whole of him, and puffs of smoke.

Every clip is drawn on the same canvas with the feet in the same place, then trimmed to
the part it uses so the pack loads quickly; character.json records where the feet are in
each clip (anchor), so clips never jump. Coordinates are pixels of cutout.png, which are
those of original.jpg. Needs numpy, pillow and opencv-python-headless. This folder starts
with "_", so the app does not load anything from it.
"""
import json
import math
import multiprocessing
import random
import sys
from pathlib import Path

import cv2
import numpy as np
from PIL import Image

HERE = Path(__file__).resolve().parent
PACK = HERE.parent

X0, Y0, X1, Y1 = 130, -330, 1090, 880      # canvas, in cutout pixels: room for arms out, hops and lightning
W, H = X1 - X0, Y1 - Y0
OUT = 0.68                                  # saved size, relative to cutout.png
SS = 3                                      # supersampling for painted strokes

# ---- where things are, in cutout pixels

# The head: everything above the collar. Its outer edge is drawn generously, through
# empty space; only the bottom matters, where it runs along the middle of the line under
# his chin and round the two bolts in his neck.
HEAD = [(450, 385), (450, 430), (466, 440), (487, 439), (499, 433), (501, 425), (507, 421), (520, 425.5),
        (535, 428.5), (553, 431), (575, 433), (600, 433.5), (625, 433.5), (650, 432), (668, 429.5), (687, 425.5),
        (703, 421.5), (716, 417.5), (726, 423), (736, 430), (748, 447), (770, 451), (792, 445), (799, 425),
        (801, 389), (836, 384), (842, 300), (845, 200), (830, 100), (760, 40), (640, 30), (510, 45), (430, 130),
        (410, 240), (412, 330), (425, 382)]
NECK_PIVOT = (602, 428)                     # the head tips about this
# What shows under the head when it lifts, or comes off: a short neck, stitched round.
NECK = [(548, 448), (546, 420), (555, 406), (578, 399), (604, 397.5), (630, 399), (653, 406), (662, 420),
        (660, 448)]
NECK_SEAM = [(549, 413), (575, 419), (604, 421), (633, 419), (659, 413)]
NECK_STITCHES = [(563, 416), (583, 420), (604, 421), (625, 420), (645, 416)]
HAIR_ROOT_Y = 178                           # hair above this row can stand on end
HEAD_CENTRE_X = 628

# Eyes: (centre, radii) of the patch that is lifted off and redrawn, and the row of the
# lower lid, which a blink closes down to.
EYES = {"L": ((525, 301), (41, 39), 333.0), "R": ((671, 301), (42, 40), 334.0)}
# Closed and smiling eyes are drawn as strokes, (points, widths).
CLOSED = {
    "L": ([(495, 322), (507, 331), (524, 335), (541, 333), (555, 324)], [3, 5.5, 6.5, 6, 3]),
    "R": ([(641, 325), (655, 334), (672, 336), (689, 332), (703, 322)], [3, 6, 6.5, 5.5, 3]),
}
HAPPY = {
    "L": ([(494, 322), (505, 305), (524, 297), (543, 303), (556, 320)], [3, 6, 7, 6, 3]),
    "R": ([(640, 320), (653, 303), (672, 297), (691, 305), (704, 322)], [3, 6, 7, 6, 3]),
}
MOUTH_AREA = [(534, 346), (560, 352), (598, 360), (632, 350), (652, 340), (662, 352), (650, 370), (625, 380),
              (598, 383), (570, 380), (546, 370)]
MOUTH_MID = (598, 362)

# The arm on our left, sleeve and hand in one piece. ARM_L_CUT is where it leaves his
# coat: from the top of the shoulder through plain cloth to where the drawing's own line
# between sleeve and coat begins, then along the middle of that line.
ARM_L_CUT = [(505, 431), (498, 452), (491, 478), (486, 503), (481, 528), (476, 550), (470, 580), (463, 603),
             (456, 617), (449, 624)]
ARM_L_PLAIN = 4                             # how many of those points are in plain cloth, with no line drawn
ARM_L_OUT = [(443, 628), (440, 640), (432, 668), (425, 678), (338, 678), (334, 552), (368, 560), (400, 512), (432, 476), (462, 440),
             (498, 420)]
SHOULDER_L = (489, 458)

# The waving arm on our right. Its cut runs down the creases where the sleeve is set in.
ARM_R_CUT = [(779, 465), (771, 490), (763, 518), (756, 542), (751, 563)]
ARM_R_OUT = [(758, 571), (770, 577), (805, 584), (846, 570), (874, 538), (888, 500), (916, 478), (916, 378), (808, 378),
             (805, 428), (797, 434), (786, 450)]
SHOULDER_R = (771, 494)

# His waving hand, with the ragged end of the shirt cuff it comes out of. HAND_CUT runs
# along the middle of the line between that cuff and the coat sleeve.
HAND_CUT = [(809, 440), (814, 456), (816, 479), (819, 486), (830, 484), (838.5, 505), (851, 495), (861, 481),
            (867, 479)]
HAND_OUT = [(882, 478), (916, 470), (916, 378), (806, 378), (806, 432)]
WRIST = (835, 469)
# The end of the sleeve under the hand: SLEEVE_END is filled with the sleeve's own
# colours and SLEEVE_RIM is the edge of the opening, drawn in.
SLEEVE_END = [(809, 440), (830, 452), (850, 465), (867, 479), (861, 481), (851, 495), (838.5, 505), (830, 484),
              (819, 486), (816, 479), (814, 456)]
SLEEVE_RIM = [(809, 441), (830, 452), (850, 465), (864, 476.5)]

# Boots. Each is cut along the middle of the zigzag line where the ragged trouser leg
# ends, and is drawn behind it. BOOT_REF is a row just under the lowest point of that
# line: the boot is carried on upwards from there, out of sight, so it can drop or tip.
BOOT_L = [(482, 759), (488, 750), (496, 743), (509.5, 757), (526, 742), (542, 759), (558, 747), (569.5, 764),
          (578, 755), (588, 762), (588, 765), (593, 769), (602, 770), (602, 852), (438, 852), (438, 764)]
BOOT_R = [(630, 768), (635, 760), (636, 756), (649.5, 749), (663, 763), (677, 745), (689.5, 751), (711, 755),
          (716, 744), (722, 752), (736, 754.5), (735.5, 762), (742, 765), (778, 767), (778, 852), (622, 852),
          (622, 770)]
BOOT_REF = {"L": 769, "R": 768}
BOOT_SHAFT = {"L": (484, 590), "R": (632, 737)}     # columns carried upwards
BOOT_HIDDEN = 46                            # how far up the hidden part goes
CROUCH = 50                                 # how far he sinks when he sits

# The bolts at his temples, for sparks and lightning; and the top of his head, for smoke.
BOLT_L, BOLT_R = (428, 250), (826, 248)
CROWN = (640, 70)

INK = (0.16, 0.09, 0.075)
MOUTH_IN = (0.36, 0.10, 0.11)
TONGUE = (0.89, 0.47, 0.44)
GLOW = (0.62, 0.90, 1.0)                    # lightning, and the sparks at his bolts
DEEP = (0.20, 0.45, 1.0)                    # the blue at the edge of the light
SPARK = (1.0, 1.0, 0.93)
FLASH = (0.82, 0.95, 1.0)                   # what he is lit with when the lightning is on him


# ---------------------------------------------------------------- helpers

def to_canvas(x, y):
    return x - X0, y - Y0


def poly_mask(points, feather=0.0):
    m = np.zeros((H, W), np.uint8)
    pts = np.array([to_canvas(*p) for p in points]) * 16
    cv2.fillPoly(m, [np.round(pts).astype(np.int32)], 255, cv2.LINE_AA, shift=4)
    m = m.astype(np.float32) / 255
    return cv2.GaussianBlur(m, (0, 0), feather) if feather else m


def ellipse_mask(centre, radii, feather=0.0):
    m = np.zeros((H, W), np.uint8)
    cx, cy = to_canvas(*centre)
    cv2.ellipse(m, (int(round(cx * 16)), int(round(cy * 16))), (int(round(radii[0] * 16)), int(round(radii[1] * 16))),
                0, 0, 360, 255, -1, cv2.LINE_AA, shift=4)
    m = m.astype(np.float32) / 255
    return cv2.GaussianBlur(m, (0, 0), feather) if feather else m


def coverage(draw):
    """Runs draw(canvas, px) on a supersampled canvas and returns the smoothed coverage.
    px maps cutout pixels to fixed-point supersampled canvas pixels."""
    c = np.zeros((H * SS, W * SS), np.uint8)
    draw(c, lambda x, y: (int(round((x - X0) * SS * 16)), int(round((y - Y0) * SS * 16))))
    return cv2.resize(c, (W, H), interpolation=cv2.INTER_AREA).astype(np.float32) / 255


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


def stroke(points, widths, smooth=True):
    """A tapering line through the points, as coverage: a smooth curve (Catmull-Rom), or
    with `smooth` off, straight from point to point."""
    pts = np.array(points, np.float64)
    wd = np.broadcast_to(np.array(widths, np.float64), (len(pts),)).copy()
    if smooth:
        dense, dw = catmull(pts, wd)
    else:
        dense, dw = [], []
        for i in range(len(pts) - 1):
            n = max(2, int(np.hypot(*(pts[i + 1] - pts[i])) * 2))
            for t in np.linspace(0, 1, n, endpoint=False):
                dense.append(pts[i] + (pts[i + 1] - pts[i]) * t)
                dw.append(wd[i] + (wd[i + 1] - wd[i]) * t)
        dense.append(pts[-1])
        dw.append(wd[-1])
        dense, dw = np.array(dense), np.array(dw)

    def draw(c, px):
        for (x, y), r in zip(dense, dw / 2):
            cv2.circle(c, px(x, y), max(1, int(round(r * SS * 16))), 255, -1, cv2.LINE_8, shift=4)
    return coverage(draw)


def shape(points, smooth=True):
    """Filled closed shape through the points, as coverage."""
    points = np.array(points, np.float64)
    dense = catmull(np.vstack([points, points[:1]]), np.ones(len(points) + 1))[0] if smooth else points

    def draw(c, px):
        cv2.fillPoly(c, [np.array([px(x, y) for x, y in dense], np.int32)], 255, cv2.LINE_8, shift=4)
    return coverage(draw)


def paint(img, cov, colour):
    """Paints an opaque colour over a premultiplied image with the given coverage."""
    m = cov[..., None]
    out = img * (1 - m)
    out[..., :3] += np.array(colour, np.float32) * m
    out[..., 3:] += m
    return out


def over(top, under):
    return top + under * (1 - top[..., 3:])


def membrane_fill(img, hole, valid, steps=600):
    """Fills `hole` with colours that blend smoothly between the `valid` pixels round its
    edge (every filled pixel becomes the average of its usable neighbours). Pixels that
    are neither are left out, so outlines next to the hole do not bleed into it."""
    ys, xs = np.nonzero(hole)
    y0, y1, x0, x1 = max(0, ys.min() - 12), ys.max() + 13, max(0, xs.min() - 12), xs.max() + 13
    sub = img[y0:y1, x0:x1, :3].copy()
    h = hole[y0:y1, x0:x1]
    use = (valid[y0:y1, x0:x1] & ~h).astype(np.float32)
    live = np.maximum(use, h.astype(np.float32))
    # Start from a coarse-to-fine blur of the usable pixels, so even the middle of a big
    # hole starts close to the answer, then relax.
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


def transform(img, matrix, interp=cv2.INTER_CUBIC):
    return cv2.warpAffine(img, matrix, (W, H), flags=interp, borderValue=(0, 0, 0, 0)).clip(0, 1)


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


def inside(mask):
    """A mask drawn in by a pixel all round. A layer that lies under another is cut with
    this instead of the mask itself, so the two overlap by a hair and no seam shows
    between them."""
    return cv2.erode(mask, np.ones((3, 3), np.uint8))


def unpremultiply(img):
    a = img[..., 3:]
    rgb = np.where(a > 1e-4, img[..., :3] / np.maximum(a, 1e-4), 0)
    return np.dstack([np.clip(rgb, 0, 1), np.clip(a, 0, 1)])


def smoothstep(t):
    t = np.clip(t, 0, 1)
    return t * t * (3 - 2 * t)


# ---------------------------------------------------------------- the face

class Face:
    """The head with its eyes and mouth lifted off, so they can be put back differently."""

    def __init__(self, base):
        self.base = base                                    # premultiplied, canvas sized
        rgb = unpremultiply(base)
        r, g, b, a = rgb[..., 0], rgb[..., 1], rgb[..., 2], rgb[..., 3]
        lum = 0.3 * r + 0.59 * g + 0.11 * b
        # Skin is a pale yellow-green, pinker where he blushes: light, and with clearly
        # less blue in it than green, which the whites of his eyes and their lilac shade
        # are not.
        self.skin = (lum > 0.6) & (g - b > 0.07) & (r > g - 0.12) & (a > 0.95)
        clean = cv2.erode(self.skin.astype(np.uint8), np.ones((5, 5), np.uint8)) > 0

        bare = base
        self.eye_patch, self.eye_hole = {}, {}
        for side, (centre, radii, _) in EYES.items():
            hole = ellipse_mask(centre, radii) > 0.5
            self.eye_hole[side] = hole
            bare = membrane_fill(bare, hole, clean)
            self.eye_patch[side] = base * ellipse_mask(centre, (radii[0] - 2, radii[1] - 2), 1.2)[..., None]
        self.bare_eyes = bare

        inside = poly_mask(MOUTH_AREA) > 0.5
        marks = inside & ~self.skin
        d = cv2.distanceTransform((~marks).astype(np.uint8), cv2.DIST_L2, 5)
        self.mouth_hole = (d <= 4) & inside
        self.bare_mouth = membrane_fill(base, self.mouth_hole, clean)
        self.cache = {}

    def eye(self, img, side, state):
        """Puts one eye back on bare skin. `state` is "open", "closed", "happy", "wide",
        or a number from 0 (open) to 1 (shut)."""
        centre, radii, lid = EYES[side]
        cx, cy = to_canvas(*centre)
        if state == "open":
            return over(self.eye_patch[side], img)
        if state == "wide":
            return over(transform(self.eye_patch[side], about(cx, cy, 0, 1.1, 1.13, 0, -1)), img)
        if state == "happy":
            return paint(img, stroke(*HAPPY[side]), INK)
        if state == "closed" or state >= 0.86:
            return paint(img, stroke(*CLOSED[side]), INK)
        # Part way shut: the eye is squeezed down towards its lower lid.
        return over(transform(self.eye_patch[side], about(cx, lid - Y0, 0, 1.0, 1 - float(state))), img)

    def mouth(self, img, state):
        if state == "smile":
            return img
        mx, my = MOUTH_MID
        hole = self.mouth_hole[..., None]
        img = np.where(hole, self.bare_mouth, img)
        if state == "open":
            # A laugh: a flat top lip, a deep curve under it, and his tongue.
            outline = [(mx - 44, my - 9), (mx - 20, my - 5), (mx, my - 4), (mx + 22, my - 6), (mx + 47, my - 12),
                       (mx + 40, my + 8), (mx + 22, my + 22), (mx, my + 27), (mx - 22, my + 21), (mx - 38, my + 8)]
            inner = shape(outline)
            img = paint(img, inner, MOUTH_IN)
            tongue = shape([(mx - 26, my + 17), (mx - 10, my + 9), (mx + 8, my + 8), (mx + 26, my + 15),
                            (mx + 14, my + 25), (mx - 12, my + 25)])
            img = paint(img, np.minimum(tongue, inner), TONGUE)
            return paint(img, stroke(outline + outline[:1], 4.6), INK)
        if state == "o":
            ring = [(mx, my - 9), (mx + 9, my - 1), (mx + 8, my + 10), (mx, my + 15), (mx - 8, my + 10), (mx - 9, my - 1)]
            img = paint(img, shape(ring), MOUTH_IN)
            return paint(img, stroke(ring + ring[:1], 4.4), INK)
        if state == "zap":
            # Teeth gritted: a zigzag.
            pts = [(mx - 40, my + 2), (mx - 27, my - 7), (mx - 14, my + 7), (mx, my - 6), (mx + 14, my + 7),
                   (mx + 27, my - 7), (mx + 41, my + 1)]
            return paint(img, stroke(pts, [3.5, 5, 5, 5, 5, 5, 3.5], smooth=False), INK)
        if state == "line":
            pts = [(mx - 20, my + 4), (mx - 6, my + 7), (mx + 8, my + 7), (mx + 22, my + 3)]
            return paint(img, stroke(pts, [3, 4.6, 4.6, 3]), INK)
        raise ValueError(state)

    def get(self, eyes, mouth):
        key = (tuple(eyes), mouth)
        if key not in self.cache:
            img = self.base
            if tuple(eyes) != ("open", "open"):
                for side in "LR":
                    img = np.where(self.eye_hole[side][..., None], self.bare_eyes, img)
                for side, state in zip("LR", eyes):
                    img = self.eye(img, side, state)
            self.cache[key] = self.mouth(img, mouth)
        return self.cache[key]


# ---------------------------------------------------------------- the puppet

class Rig:
    def __init__(self):
        base = load_base()
        self.base = base
        alpha = base[..., 3]
        self.grid = np.meshgrid(np.arange(W, dtype=np.float32), np.arange(H, dtype=np.float32))

        # The floor is the lowest row of the drawing, and he stands midway between the
        # outer edges of his boots.
        ys, xs = np.nonzero(alpha > 0.5)
        floor = ys.max()
        sole = np.nonzero(alpha[floor - 30:floor + 1].max(axis=0) > 0.5)[0]
        self.feet = ((sole.min() + sole.max()) / 2 + X0, floor + 1 + Y0)

        ink = np.array(INK, np.float32)
        self.face = Face(base)
        self.head_mask = poly_mask(HEAD)[..., None]

        arm_l = poly_mask(ARM_L_CUT + ARM_L_OUT)
        arm_r = poly_mask(ARM_R_CUT + ARM_R_OUT)
        hand = poly_mask(HAND_CUT + HAND_OUT)
        boot = {"L": poly_mask(BOOT_L), "R": poly_mask(BOOT_R)}

        # Each arm leaves the coat through plain cloth, where the drawing has no line. So
        # an arm takes a strip of the coat with it there, fading out, which is only drawn
        # where it lies on the body: no edge shows until the arm has turned a long way.
        # Where the arm swings clear of the body instead, the cut gets an outline, kept
        # under the arm so that it only shows outside it.
        def strip(cut, reach):
            pts = np.array(cut, np.float64)
            back = pts - np.array([math.copysign(6.0, reach), 0.0])
            inner = pts + np.array([reach, 0.0])
            return poly_mask(list(map(tuple, back)) + list(map(tuple, inner[::-1])), 2.5)
        clear = 1 - inside(self.head_mask[..., 0])
        self.arm_l = base * (arm_l * clear)[..., None]
        self.arm_l_strip = base * (strip(ARM_L_CUT[:ARM_L_PLAIN], 13) * clear)[..., None]
        self.arm_l_edge = paint(np.zeros_like(base), stroke(ARM_L_CUT[:ARM_L_PLAIN], 4.6) * alpha, ink)
        self.arm_r_strip = base * strip(ARM_R_CUT, -13)[..., None]
        self.arm_r_edge = paint(np.zeros_like(base), stroke(ARM_R_CUT[:-1] + [(753, 556)], 4.6) * alpha, ink)

        # The waving arm: its sleeve without the hand, closed off at the end where the
        # hand comes out, and the hand.
        sleeve = base * (arm_r * (1 - inside(hand)) * clear)[..., None]
        rgb = unpremultiply(base)
        lum = rgb[..., :3] @ np.array([0.3, 0.59, 0.11], np.float32)
        cloth = np.median(rgb[..., :3][(sleeve[..., 3] > 0.95) & (lum > 0.28)], axis=0)
        filled = paint(np.zeros_like(base), poly_mask(SLEEVE_END), cloth * 0.62)     # the dark inside of the sleeve
        filled = paint(filled, stroke(SLEEVE_RIM, 4.6) * poly_mask(HAND_CUT + HAND_OUT), ink)
        self.sleeve_r = over(sleeve, filled)
        self.hand = base * hand[..., None]

        # The body: what is left, with the side of his coat drawn in where each arm was,
        # and his neck behind it.
        torso = base * ((1 - inside(self.head_mask[..., 0])) * (1 - inside(arm_l)) * (1 - inside(arm_r))
                        * (1 - boot["L"]) * (1 - boot["R"]))[..., None]
        side_l = [(504.5, 435)] + ARM_L_CUT[1:ARM_L_PLAIN + 1]
        torso = paint(torso, stroke(side_l, [4.6] * ARM_L_PLAIN + [3.5]) * torso[..., 3], ink)
        side_r = [(778, 468.5)] + ARM_R_CUT[1:-1] + [(752, 559)]
        torso = paint(torso, stroke(side_r, 4.6) * torso[..., 3], ink)
        skin = np.median(rgb[..., :3][self.face.skin & (self.head_mask[..., 0] > 0.5)], axis=0)
        neck = paint(np.zeros_like(base), shape(NECK), skin * np.array([0.84, 0.86, 0.80], np.float32))
        neck = paint(neck, stroke(NECK_SEAM, 2.6), ink)
        for x, y in NECK_STITCHES:
            neck = paint(neck, stroke([(x - 1, y - 6), (x + 1, y + 6)], 2.6), ink)
        neck = paint(neck, stroke(NECK, 4.6), ink)
        self.torso = over(torso, neck)

        # Boots: each carried on upwards behind the trouser leg from a row of its own.
        self.boot = {}
        for side in "LR":
            layer = base * cv2.dilate(boot[side], np.ones((3, 3), np.uint8))[..., None]
            ref = BOOT_REF[side] - Y0
            c0, c1 = BOOT_SHAFT[side][0] - X0, BOOT_SHAFT[side][1] - X0
            rows = slice(ref - BOOT_HIDDEN, ref)
            hidden = np.broadcast_to(base[ref, c0:c1], (BOOT_HIDDEN, c1 - c0, 4))
            layer[rows, c0:c1] = over(layer[rows, c0:c1], hidden)
            self.boot[side] = layer
        self.heel = {"L": (535, self.feet[1]), "R": (690, self.feet[1])}

    # ---- where each part goes

    def body_matrix(self, lean=0.0, squash=0.0, dx=0.0, dy=0.0, **_):
        fx, fy = to_canvas(*self.feet)
        return about(fx, fy, lean, 1 + 0.6 * squash, 1 - squash, dx, dy)

    def upper_matrix(self, crouch=0.0, **spec):
        """Everything but the boots: sunk by the crouch, then moved with the body."""
        return compose(self.body_matrix(**spec), about(0, 0, dy=crouch * CROUCH))

    def head_matrix(self, head=0.0, head_dx=0.0, head_dy=0.0, head_turn=0.0, **spec):
        nx, ny = to_canvas(*NECK_PIVOT)
        m = about(nx, ny, head, 1.0, 1.0, head_dx, head_dy)
        if head_turn:
            # Off his shoulders, the head turns about its own middle.
            cx, cy = m @ np.array([*to_canvas(HEAD_CENTRE_X, 250), 1.0])
            m = compose(about(cx, cy, head_turn), m)
        return compose(self.upper_matrix(**spec), m)

    def arm_l_matrix(self, arm_l=0.0, **spec):
        return compose(self.upper_matrix(**spec), about(*to_canvas(*SHOULDER_L), arm_l))

    def arm_r_matrix(self, arm_r=0.0, **spec):
        return compose(self.upper_matrix(**spec), about(*to_canvas(*SHOULDER_R), -arm_r))

    def hand_matrix(self, hand=0.0, **spec):
        return compose(self.arm_r_matrix(**spec), about(*to_canvas(*WRIST), hand))

    def boot_matrix(self, side, lift=(0.0, 0.0), tip=(0.0, 0.0), spread=0.0, **spec):
        i = "LR".index(side)
        hx, hy = to_canvas(*self.heel[side])
        out = -spread if side == "L" else spread
        return compose(self.body_matrix(**spec), about(hx, hy, tip[i], 1.0, 1.0, out, -lift[i]))

    def place(self, point, part="head", **spec):
        """Where a point of the drawing (cutout pixels) ends up on the canvas in a pose,
        going with the part named."""
        m = {"head": self.head_matrix, "body": self.upper_matrix, "hand": self.hand_matrix,
             "arm_l": self.arm_l_matrix}[part](**spec)
        return m @ np.array([*to_canvas(*point), 1.0])

    # ---- drawing a pose

    def head_layer(self, eyes, mouth, hair):
        img = self.face.get(eyes, mouth) * self.head_mask
        if hair:
            # Hair on end: everything above the hairline is stretched upwards and
            # outwards, more the higher it is.
            gx, gy = self.grid
            root = HAIR_ROOT_Y - Y0
            cx = HEAD_CENTRE_X - X0
            up = np.maximum(root - gy, 0)
            sy = 1 + 0.58 * hair
            src_y = np.where(gy < root, root - up / sy, gy)
            spread = 1 + 0.0020 * hair * np.maximum(root - src_y, 0)
            src_x = cx + (gx - cx) / spread
            img = cv2.remap(img, src_x.astype(np.float32), src_y.astype(np.float32), cv2.INTER_CUBIC,
                            borderMode=cv2.BORDER_CONSTANT).clip(0, 1)
        return img

    def pose(self, eyes=("open", "open"), mouth="smile", hair=0.0, flash=0.0, behind=False, **spec):
        boots = None
        for side in "LR":
            layer = self.boot[side]
            m = self.boot_matrix(side, **spec)
            layer = transform(layer, m) if moved(m) else layer
            boots = layer if boots is None else over(layer, boots)

        def placed(layer, m):
            return transform(layer, m) if moved(m) else layer
        torso = placed(self.torso, self.upper_matrix(**spec))
        img = over(torso, boots)
        on_body = torso[..., 3:]
        for arm, strip, edge, m in ((self.arm_l, self.arm_l_strip, self.arm_l_edge, self.arm_l_matrix(**spec)),
                                    (self.sleeve_r, self.arm_r_strip, self.arm_r_edge, self.arm_r_matrix(**spec))):
            img = over(placed(edge, m) * (1 - on_body), img)
            img = over(placed(strip, m) * on_body, img)
            img = over(placed(arm, m), img)
        head = placed(self.head_layer(eyes, mouth, hair), self.head_matrix(**spec))
        hand = placed(self.hand, self.hand_matrix(**spec))
        # His hand goes in front of his head, unless the head is off and flying past it.
        img = over(head, over(hand, img)) if behind else over(hand, over(head, img))
        if flash:
            # Lit by the lightning: everything goes pale blue-white, the light parts of him
            # most and the outlines least, so he can still be made out.
            a = img[..., 3:]
            lum = (img[..., :3] @ np.array([0.3, 0.59, 0.11], np.float32))[..., None]
            lit = np.array(FLASH, np.float32) * a
            img = np.dstack([img[..., :3] + (lit - img[..., :3]) * (flash * (0.3 + 0.62 * lum)), a[..., 0]])
        fx_back, fx_front = effects(spec)
        if fx_back is not None:
            img = over(img, fx_back)
        if fx_front is not None:
            img = over(fx_front, img)
        return img

    @property
    def anchor(self):
        fx, fy = to_canvas(*self.feet)
        return [round(float(fx) * OUT, 1), round(float(fy) * OUT, 1)]


def load_base():
    rgba = np.asarray(Image.open(HERE / "cutout.png").convert("RGBA"), np.float32) / 255
    rgba[..., :3] *= rgba[..., 3:]
    base = np.zeros((H, W, 4), np.float32)
    h, w = rgba.shape[:2]
    sx0, sy0 = max(X0, 0), max(Y0, 0)
    sx1, sy1 = min(X1, w), min(Y1, h)
    base[sy0 - Y0:sy1 - Y0, sx0 - X0:sx1 - X0] = rgba[sy0:sy1, sx0:sx1]
    return base


def to_image(img):
    out = cv2.resize(img, (int(round(W * OUT)), int(round(H * OUT))), interpolation=cv2.INTER_AREA)
    return Image.fromarray((unpremultiply(out) * 255 + 0.5).astype(np.uint8), "RGBA")


# ---------------------------------------------------------------- effects

def sparkle(cx, cy, size, angle=0.0):
    """A four-pointed star as coverage, centred on canvas pixel (cx, cy)."""
    pts = []
    for i in range(8):
        r = size if i % 2 == 0 else size * 0.22
        t = math.radians(angle) + i * math.pi / 4
        pts.append((cx + X0 + r * math.cos(t), cy + Y0 + r * math.sin(t)))
    return shape(np.array(pts), smooth=False)


def glow_layer(cov, blur=6.0, strength=0.8):
    """A soft-edged light: the shape itself white-hot, with a pale blue halo that deepens
    to blue at its edge, so it shows on a light desktop as well as a dark one."""
    halo = np.clip(cv2.GaussianBlur(cov, (0, 0), blur) * strength * 1.6, 0, 1)
    a = np.clip(np.maximum(cov, halo * 0.85), 0, 1)
    core = np.clip(cov, 0, 1)[..., None]
    edge = np.array(DEEP, np.float32) + (np.array(GLOW, np.float32) - np.array(DEEP, np.float32)) * halo[..., None]
    rgb = edge * (1 - core) + np.array(SPARK, np.float32) * core
    return np.dstack([rgb * a[..., None], a])


def jagged(a, b, seed, wander=0.16, depth=5):
    """A lightning path from a to b (canvas pixels): the straight line broken in the
    middle and pushed sideways, again and again."""
    rnd = random.Random(seed)
    pts = [np.array(a, float), np.array(b, float)]
    for _ in range(depth):
        nxt = [pts[0]]
        for p, q in zip(pts, pts[1:]):
            d = q - p
            mid = (p + q) / 2 + np.array([-d[1], d[0]]) * rnd.uniform(-wander, wander)
            nxt += [mid, q]
        pts = nxt
    return pts


def effects(spec):
    """The lights and smoke a pose asks for, as (behind him, in front of him). Each entry
    of `fx` is (kind, things); positions are canvas pixels."""
    back = front = None
    for kind, args in spec.get("fx", []):
        if kind == "sparkles":                              # (x, y, size, angle)
            cov = np.zeros((H, W), np.float32)
            for x, y, size, ang in args:
                cov = np.maximum(cov, sparkle(x, y, size, ang))
            layer = glow_layer(cov, 5, 1.0)
        elif kind == "lightning":                           # (from, to, seed, width)
            cov = np.zeros((H, W), np.float32)
            for a, b, seed, width in args:
                path = [(x + X0, y + Y0) for x, y in jagged(a, b, seed)]
                cov = np.maximum(cov, stroke(path, np.linspace(width, width * 0.55, len(path)), smooth=False))
                # A fork or two off the main stroke.
                rnd = random.Random(seed * 7 + 1)
                for _ in range(2):
                    i = rnd.randrange(len(path) // 4, len(path) * 3 // 4)
                    tip = (path[i][0] + rnd.uniform(-70, 70), path[i][1] + rnd.uniform(30, 90))
                    fork = [(x + X0, y + Y0) for x, y in jagged(to_canvas(*path[i]), to_canvas(*tip), seed + 31 * i, 0.2, 3)]
                    cov = np.maximum(cov, stroke(fork, np.linspace(width * 0.5, 1.2, len(fork)), smooth=False))
            layer = glow_layer(cov, 7, 1.0)
        elif kind == "smoke":                               # (x, y, radius, opacity)
            layer = np.zeros((H, W, 4), np.float32)
            for x, y, radius, opacity in args:
                puff = np.zeros((H, W), np.float32)
                for ox, oy, rr in ((0, 0, 1.0), (-0.55, 0.25, 0.72), (0.6, 0.2, 0.68), (0.1, -0.5, 0.7)):
                    cv2.circle(puff, (int(round((x + ox * radius) * 16)), int(round((y + oy * radius) * 16))),
                               int(round(radius * rr * 16)), 1.0, -1, cv2.LINE_AA, shift=4)
                rim = np.clip(puff - cv2.erode(puff, np.ones((7, 7), np.uint8)), 0, 1)
                one = paint(np.zeros((H, W, 4), np.float32), puff, (0.80, 0.80, 0.84))
                one = paint(one, rim * 0.8, (0.50, 0.50, 0.56))
                layer = over(one * opacity, layer)
        else:
            raise ValueError(kind)
        front = layer if front is None else over(layer, front)
    return back, front


# ---------------------------------------------------------------- timing

def frames_from(times, pose_at):
    """Samples pose_at(t) at the given times; each frame lasts until the next one."""
    return [(pose_at(t), (times[i + 1] - t) * 1000) for i, t in enumerate(times[:-1])]


def even(period, fps, start=0.0):
    n = max(1, int(round(period * fps)))
    return [start + period * i / n for i in range(n + 1)]


def bump(t, start, length):
    """0 -> 1 -> 0 over [start, start + length], smooth."""
    u = (t - start) / length
    return math.sin(math.pi * u) ** 2 if 0 <= u <= 1 else 0.0


def ramp(t, start, length):
    """0 before start, 1 after start + length, smooth in between."""
    u = min(1.0, max(0.0, (t - start) / length))
    return u * u * (3 - 2 * u)


def settle(t, start, freq=3.2, decay=5.0):
    """A wobble that starts at `start` with a kick and dies away: for things that land."""
    u = t - start
    return math.exp(-decay * u) * math.sin(2 * math.pi * freq * u) if u >= 0 else 0.0


# ---------------------------------------------------------------- the clips

OPEN, SHUT, HAPPY_EYES, WIDE = ("open", "open"), ("closed", "closed"), ("happy", "happy"), ("wide", "wide")


def blink(f, **pose):
    for lids, ms in ((0.45, 40), (1.0, 70), (0.5, 50)):
        f.append((dict(pose, eyes=(lids, lids)), ms))


def idle(rig):
    """Mostly still, which the app breathes for him. Blinks, a tip of the head, a wave,
    and now and then a spark at one of his bolts."""
    f = [(dict(), 2000)]
    blink(f)
    f.append((dict(), 900))

    # A wave: the hand wags at the wrist while the arm rocks a little, and he beams.
    def wave(t):
        on = ramp(t, 0.0, 0.25) * (1 - ramp(t, 1.55, 0.3))
        wag = math.sin(2 * math.pi * 2.4 * t)
        return dict(hand=13 * wag * on, arm_r=(5 + 4 * math.sin(2 * math.pi * 2.4 * t - 0.9)) * on,
                    head=2.5 * on, eyes=HAPPY_EYES if 0.2 < t < 1.6 else OPEN, mouth="open" if 0.2 < t < 1.6 else "smile")
    f += frames_from(even(1.9, 14), wave)
    f.append((dict(), 1300))
    blink(f)
    f.append((dict(), 110))
    blink(f)
    f.append((dict(), 1000))

    # He tips his head to one side, holds it, and comes back.
    for head, ms in ((-1.8, 60), (-4.2, 60), (-5.5, 1200), (-3.6, 60), (-1.4, 60)):
        f.append((dict(head=head, arm_l=-0.5 * head), ms))
    f.append((dict(), 1200))

    # A spark jumps at the bolt in his temple; he starts, and blinks it off.
    bx, by = rig.place(BOLT_R)
    for k, ms in enumerate((60, 60, 60, 70)):
        size = (26, 44, 34, 18)[k]
        f.append((dict(eyes=WIDE if k else OPEN, mouth="o" if k else "smile", head=1.5 if k else 0, hair=0.12 * (k in (1, 2)),
                       fx=[("sparkles", [(bx + 14 - 4 * k, by - 6 * k, size, 20 * k), (bx + 30, by + 14 - 10 * k, size * 0.5, 45)])]), ms))
    f.append((dict(eyes=WIDE, mouth="o", head=1.5), 260))
    blink(f)
    f.append((dict(), 1500))
    blink(f)
    f.append((dict(), 700))
    return f


ARM_DOWN = 80.0                             # how far the waving arm turns down to hang at his side


def walk(rig):
    """One stride (two steps) of a monster's lumber. With a walk clip the app adds no
    motion of its own, so the rock and the bob are drawn in. He rocks stiffly from boot
    to boot, picking each one up as his weight comes off it; his head stays more upright
    than the rest of him, and both arms hang and swing, one forward as the other goes back."""
    period, step = 0.72, 30.0

    def pose(t):
        p = 2 * math.pi * t / period
        s, c = math.sin(p), math.cos(p)
        lean = 4.4 * s                                      # over the boot on our right when s > 0
        lift = (step * max(0.0, s) ** 1.2, step * max(0.0, -s) ** 1.2)
        dy = -5 * abs(s) + 2.5
        return dict(lean=lean, dy=dy, lift=lift, tip=(-9 * max(0.0, s), 9 * max(0.0, -s)), head=-2.8 * s,
                    head_dy=2.2 * c * c, arm_l=6 + 10 * s, arm_r=-ARM_DOWN + 4 + 10 * s, hand=6 + 5 * math.sin(p - 0.8))
    return frames_from(even(period, 22), pose)


def sit(rig):
    """Sat down in a heap with his boots sticking out from under him. Blinks, and looks
    pleased with himself for a moment."""
    pose = dict(crouch=1.0, spread=6, tip=(-6, 6), arm_l=5, arm_r=-ARM_DOWN, hand=6)
    f = [(dict(pose), 2300)]
    blink(f, **pose)
    f.append((dict(pose), 1700))
    for head, ms in ((2, 70), (4.5, 70)):
        f.append((dict(pose, head=head), ms))
    f.append((dict(pose, head=5.5, eyes=HAPPY_EYES), 1300))
    for head, ms in ((4, 70), (1.5, 70)):
        f.append((dict(pose, head=head), ms))
    f.append((dict(pose), 900))
    blink(f, **pose)
    f.append((dict(pose), 600))
    return f


def sleep(rig):
    """Asleep sitting up, head dropped to one side and his arms down. The app adds the
    breathing and the Zs."""
    return [(dict(crouch=1.0, spread=6, tip=(-6, 6), eyes=SHUT, mouth="line", head=9, head_dy=7, head_dx=4,
                  arm_l=3, arm_r=-ARM_DOWN - 2, hand=5), 1000)]


def bop(rig):
    """What he does during the built-in dance moves, which add their own bounces, leans
    and spins: two beats. His waving arm punches up on each beat and the other swings
    out, his head rocks from side to side, and he laughs on one beat and grins on the next."""
    beat = 0.5

    def pose(t):
        b = t / beat
        hit = math.exp(-5.5 * (b % 1.0))                    # 1 on the beat, dying away after it
        side = 1 if int(b) % 2 == 0 else -1
        return dict(arm_r=22 * hit - 4, hand=11 * side * hit, arm_l=6 + 26 * hit, head=4.5 * side * (0.35 + 0.65 * hit),
                    head_dy=3 * hit, eyes=HAPPY_EYES if side > 0 else OPEN, mouth="open" if side > 0 else "smile")
    return frames_from(even(2 * beat, 20), pose)


def monster_mash(rig):
    """Four beats. Two great stomps, one boot and then the other, arms held out stiff like
    a monster in an old film; then both arms go up twice with a hop and a laugh. Clip
    dances get no motion from the app, so the stomps and the hops are drawn in."""
    beat = 0.5

    def pose(t):
        b = t / beat
        if b < 2:
            # Stomps: the boot goes up through the first part of the beat and comes
            # down hard on the next one, with a jolt as it lands.
            k = int(b)
            u = b - k
            up = math.sin(math.pi * min(1.0, u / 0.82)) ** 0.8 * (1 if u < 0.82 else 0)
            jolt = math.exp(-9 * u) if (k or b > 0) else 0.0
            side = 1 if k == 0 else -1                      # +1: the boot on our left is the one in the air
            lift = (34 * up, 0.0) if side > 0 else (0.0, 34 * up)
            tip = (-9 * up, 0.0) if side > 0 else (0.0, 9 * up)
            return dict(lean=5.5 * side * up - 2.0 * side * jolt, lift=lift, tip=tip, squash=0.05 * jolt,
                        arm_l=58 + 5 * up, arm_r=4 - 5 * up, hand=-14, head=-5 * side * up, head_dy=5 * jolt,
                        eyes=OPEN, mouth="line" if u < 0.82 else "open")
        # Arms up, twice, with a hop.
        u = (b - 2) % 1.0
        hop = math.sin(math.pi * min(1.0, u / 0.7)) if u < 0.7 else 0.0
        land = math.exp(-10 * (u - 0.7)) if u >= 0.7 else (math.exp(-9 * u) if b >= 3 else 0.0)
        return dict(dy=-30 * hop, squash=0.07 * land - 0.03 * hop, lift=(7 * hop, 7 * hop), tip=(-6 * hop, 6 * hop),
                    arm_l=58 + 34 * hop, arm_r=4 + 26 * hop, hand=-14 + 24 * hop, head=4 * math.sin(2 * math.pi * u) * hop,
                    head_dy=-3 * hop + 5 * land, eyes=HAPPY_EYES, mouth="open")
    return frames_from(even(4 * beat, 18), pose)


def its_alive(rig):
    """Eight beats. Sparks gather at his bolts and he looks up; lightning comes down out
    of the sky into both of them and he goes rigid, hair on end, arms out, lit up and
    shaking; it lets go of him and he stands there smoking, shakes his head, and throws
    both arms up, delighted."""
    beat = 0.5
    total = 8 * beat
    strike, release = 2 * beat, 5 * beat
    SKY = to_canvas(0, -185)[1]                             # where the lightning comes in from

    def pose(t):
        if t < strike:
            # Charging: sparks at the bolts, growing, and a worried look upwards.
            u = t / strike
            p = dict(eyes=OPEN if u < 0.35 else WIDE, mouth="smile" if u < 0.35 else "o", head=-2 * ramp(t, 0.3, 0.3),
                     head_dy=-2 * ramp(t, 0.3, 0.3), arm_l=8 * u, arm_r=-6 * u, hair=0.25 * u * u)
            frame = int(round(t * 16))
            stars = []
            for k, bolt in enumerate((BOLT_L, BOLT_R)):
                x, y = rig.place(bolt, **p)
                rnd = random.Random(frame * 2 + k)
                if u > 0.15:
                    stars.append((x + rnd.uniform(-12, 12), y + rnd.uniform(-16, 10), 14 + 30 * u * rnd.uniform(0.6, 1), rnd.uniform(0, 90)))
                if u > 0.55:
                    stars.append((x + rnd.uniform(-22, 22), y + rnd.uniform(-30, 16), 10 + 16 * u * rnd.random(), rnd.uniform(0, 90)))
            if stars:
                p["fx"] = [("sparkles", stars)]
            return p
        if t < release:
            # The strike. He is stiff as a board and shaking; every frame the lightning
            # takes a new path, and every other frame he is lit white.
            frame = int(round((t - strike) * 16))
            rnd = random.Random(1000 + frame)
            on = ramp(t, strike, 0.08)
            p = dict(eyes=WIDE, mouth="zap", hair=on * (0.86 + 0.14 * rnd.random()), dx=rnd.uniform(-5, 5), dy=-10 * on + rnd.uniform(-4, 2),
                     lean=rnd.uniform(-1.6, 1.6), arm_l=62 + rnd.uniform(-5, 5), arm_r=18 + rnd.uniform(-5, 5), hand=rnd.uniform(-14, 14),
                     head=rnd.uniform(-2.5, 2.5), lift=(6 * rnd.random(), 6 * rnd.random()), tip=(-8, 8), spread=5,
                     flash=(1.0 if frame % 3 == 0 else 0.22) * on)
            bolts, stars = [], []
            for k, bolt in enumerate((BOLT_L, BOLT_R)):
                x, y = rig.place(bolt, **p)
                top = (x + (-120 if k == 0 else 120) + rnd.uniform(-40, 40), SKY)
                bolts.append((top, (x, y), 5000 + frame * 2 + k, 9.5))
                stars.append((x, y, 40 + 22 * rnd.random(), rnd.uniform(0, 90)))
            hx, hy = rig.place(WRIST, "hand", **p)
            stars.append((hx + rnd.uniform(0, 60), hy - rnd.uniform(40, 110), 18 + 12 * rnd.random(), rnd.uniform(0, 90)))
            p["fx"] = [("lightning", bolts), ("sparkles", stars)]
            return p
        # Let go. He sags, smoking and dazed, his hair settling; then shakes it off and
        # throws his arms up.
        u = t - release
        dazed = u < 0.75
        shake = 7 * math.sin(2 * math.pi * 5 * (u - 0.75)) * bump(u, 0.75, 0.4)
        cheer = ramp(u, 1.05, 0.18) * (1 - ramp(u, 1.38, 0.12))
        p = dict(eyes=((0.35, 0.35) if u < 0.55 else SHUT) if dazed else (HAPPY_EYES if cheer > 0.3 else OPEN),
                 mouth=("o" if dazed else ("open" if cheer > 0.3 else "smile")),
                 hair=0.55 * math.exp(-3.2 * u) * (1 + 0.5 * math.cos(2 * math.pi * 3 * u)) if u < 1.2 else 0.0,
                 squash=0.06 * math.exp(-6 * u) - 0.03 * cheer, dy=-22 * bump(u, 1.02, 0.36),
                 lift=(5 * bump(u, 1.02, 0.36),) * 2,
                 arm_l=62 * (1 - ramp(u, 0.0, 0.35)) + 84 * cheer, arm_r=18 * (1 - ramp(u, 0.0, 0.35)) + 24 * cheer,
                 hand=12 * math.sin(2 * math.pi * 4 * u) * cheer, head=5 * math.sin(2 * math.pi * 1.2 * u) * (1 - ramp(u, 0.5, 0.25)) + shake,
                 head_dy=6 * (1 - ramp(u, 0.45, 0.3)))
        if u < 1.15:
            cx, cy = rig.place(CROWN, **dict(p, hair=0.0))
            puffs = []
            for k in range(3):
                age = u - 0.14 * k
                if 0 < age < 0.85:
                    puffs.append((cx - 46 + 46 * k + 16 * math.sin(5 * age + k), cy - 6 - 105 * age, 15 + 26 * age, 0.85 * (1 - age / 0.85) ** 0.8))
            if puffs:
                p["fx"] = [("smoke", puffs)]
        return p
    return frames_from(even(total, 16), pose)


def dangle(rig):
    """Picked up, and falling: wide eyes, a little "o", boots kicking and both arms waving."""
    period = 0.6

    def pose(t):
        p = 2 * math.pi * t / period
        s = math.sin(p)
        return dict(eyes=WIDE, mouth="o", squash=-0.035, lift=(9 + 9 * s, 9 - 9 * s), tip=(-10 * s - 4, -10 * s + 4),
                    arm_l=40 + 14 * math.sin(p + 0.6), arm_r=14 + 10 * math.sin(p + 2.2), hand=14 * math.sin(2 * p),
                    head=3 * math.sin(p + 1.2), hair=0.16 + 0.05 * math.sin(2 * p))
    return frames_from(even(period, 16), pose)


def lose_head(rig):
    """An action, about four seconds. A spark at his neck, and his head pops clean off:
    up it goes, turning right over, while the rest of him throws up its hands. It comes
    down, he catches it on his neck with a thump, wobbles, and gives a wave to show that
    all is well. He starts and ends standing as in the idle clip."""
    pop, flight = 0.7, 1.25
    land = pop + flight
    height = 300.0

    def pose(t):
        if t < pop:
            # A wind-up: he sinks a little and a spark fizzes at the bolt in his neck.
            u = t / pop
            p = dict(squash=0.05 * bump(t, 0.25, 0.45), head_dy=4 * bump(t, 0.25, 0.45), eyes=OPEN if u < 0.4 else WIDE,
                     mouth="smile" if u < 0.4 else "o", head=2 * math.sin(2 * math.pi * 9 * t) * ramp(t, 0.3, 0.2))
            if u > 0.35:
                frame = int(round(t * 16))
                rnd = random.Random(frame)
                x, y = rig.place((770, 420), **p)
                p["fx"] = [("sparkles", [(x + rnd.uniform(-6, 12), y + rnd.uniform(-8, 8), 20 + 26 * u * rnd.random(), rnd.uniform(0, 90))])]
            return p
        if t < land:
            # Off it comes: up and over, and back down the way it went.
            u = (t - pop) / flight
            rise = 4 * u * (1 - u)
            return dict(head_dy=-height * rise, head_dx=14 * math.sin(math.pi * u), head_turn=360 * smoothstep(u),
                        eyes=WIDE, mouth="o", hair=0.25 * rise, behind=True,
                        arm_l=95 * ramp(t, pop, 0.16), arm_r=30 * ramp(t, pop, 0.16), hand=12 * math.sin(2 * math.pi * 5 * t),
                        squash=-0.03 * bump(t, pop, 0.3), lift=(4 * bump(t, pop, 0.4),) * 2)
        # Caught. A thump, a wobble, a blink, and a wave.
        u = t - land
        thump = math.exp(-7 * u)
        waving = ramp(u, 0.75, 0.2) * (1 - ramp(u, 1.75, 0.25))
        eyes = SHUT if u < 0.3 else ((0.5, 0.5) if u < 0.38 else (HAPPY_EYES if waving > 0.4 else OPEN))
        return dict(squash=0.09 * thump, head_dy=9 * thump, head=9 * settle(t, land, 3.0, 3.6), eyes=eyes,
                    mouth="line" if u < 0.38 else ("open" if waving > 0.4 else "smile"),
                    arm_l=95 * (1 - ramp(u, 0.1, 0.4)), arm_r=30 * (1 - ramp(u, 0.1, 0.4)) + (5 + 4 * math.sin(2 * math.pi * 2.4 * u - 0.9)) * waving,
                    hand=13 * math.sin(2 * math.pi * 2.4 * u) * waving)
    return frames_from(even(land + 2.05, 16), pose) + [(dict(), 100)]


CLIPS = {
    # key: (file, menu name or None, frames)
    "idle": ("idle.webp", None, idle),
    "walk": ("walk.webp", None, walk),
    "sit": ("sit.webp", None, sit),
    "dance": ("dance.webp", "Monster Bop", bop),
    "dance_monster_mash": ("dance_monster_mash.webp", "Monster Mash", monster_mash),
    "dance_its_alive": ("dance_its_alive.webp", "It's Alive!", its_alive),
    "action_lose_head": ("action_lose_head.webp", "Lose His Head", lose_head),
    "drag": ("drag.webp", None, dangle),
    "sleep": ("sleep.png", None, sleep),
}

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
        return pool.map(render, specs, chunksize=1)


def save_parts(rig):
    """The puppet's pieces pulled apart on one page, to check the cuts."""
    page = np.zeros((H, W, 4), np.float32)
    for layer, (dx, dy) in ((rig.boot["L"], (-30, 70)), (rig.boot["R"], (30, 70)), (rig.torso, (0, 0)),
                            (rig.arm_l_edge, (-80, 10)), (rig.arm_l, (-80, 10)), (rig.arm_r_edge, (80, 20)), (rig.sleeve_r, (80, 20)), (rig.hand, (120, -30)),
                            (rig.head_layer(OPEN, "smile", 0.0), (0, -110))):
        page = over(transform(layer, about(0, 0, dx=dx, dy=dy)), page)
    back = np.zeros((H, W, 4), np.float32)
    back[...] = (0.16, 0.17, 0.25, 1.0)
    to_image(over(page, back)).save(HERE / "parts.png")


def main():
    global RIG
    cv2.setNumThreads(1)                                    # the frames are spread over cores instead
    RIG = rig = Rig()
    only = [a for a in sys.argv[1:] if not a.startswith("--")]
    print("feet at", [round(float(v), 1) for v in rig.feet], "-> anchor", rig.anchor)
    if "--parts" in sys.argv:
        save_parts(rig)
        return
    manifest = {"name": "Frankie", "height": 165, "facing": "right", "removeBackground": False, "clips": {}}
    old = json.loads((PACK / "character.json").read_text())["clips"] if (PACK / "character.json").exists() else {}
    sheet_rows = []
    for key, (file, name, make) in CLIPS.items():
        clip = {"file": file, "anchor": old.get(key, {}).get("anchor", rig.anchor)}
        if name:
            clip["name"] = name
        manifest["clips"][key] = clip
        if only and key not in only:
            continue
        frames = make(rig)
        images = render_all([spec for spec, _ in frames])
        # Keep only the part of the canvas the clip uses: the app decodes every pixel of
        # every frame when the pack loads, so empty margins would only slow that down.
        boxes = [im.getbbox() for im in images]
        x0, y0 = max(0, min(b[0] for b in boxes) - 2), max(0, min(b[1] for b in boxes) - 2)
        x1 = min(images[0].width, max(b[2] for b in boxes) + 2)
        y1 = min(images[0].height, max(b[3] for b in boxes) + 2)
        images = [im.crop((x0, y0, x1, y1)) for im in images]
        clip["anchor"] = [round(rig.anchor[0] - x0, 1), round(rig.anchor[1] - y0, 1)]
        # Whole 10 ms steps (what GIF and most viewers keep), rounded on the running total
        # so a clip stays exactly as long as it should be: on the beat.
        ends = np.round(np.cumsum([ms for _, ms in frames]) / 10) * 10
        durations = [int(max(20, d)) for d in np.diff(np.concatenate([[0], ends]))]
        path = PACK / file
        if len(images) == 1:
            images[0].save(path, optimize=True)
        else:
            images[0].save(path, save_all=True, append_images=images[1:], duration=durations, loop=0,
                           lossless=False, quality=90, alpha_quality=100, method=4)
        sheet_rows.append((key, images))
        print(f"{file}: {len(images)} frames, {images[0].width}x{images[0].height}, {sum(durations) / 1000:.2f}s, "
              f"{path.stat().st_size // 1024} KB")

    (PACK / "character.json").write_text(json.dumps(manifest, indent=2) + "\n")

    if "--sheet" in sys.argv:
        cell = 150
        cols = min(30, max(len(im) for _, im in sheet_rows))
        rows = sum((len(im) + cols - 1) // cols for _, im in sheet_rows)
        sheet = Image.new("RGBA", (cols * cell, rows * cell), (40, 44, 64, 255))
        r = 0
        for _, images in sheet_rows:
            for i, im in enumerate(images):
                t = im.copy()
                t.thumbnail((cell, cell), Image.LANCZOS)
                sheet.alpha_composite(t, ((i % cols) * cell + (cell - t.width) // 2,
                                          (r + i // cols) * cell + (cell - t.height) // 2))
            r += (len(images) + cols - 1) // cols
        sheet.save(HERE / "sheet.png")


if __name__ == "__main__":
    main()
