#!/usr/bin/env python3
"""Makes Biscuit, the corgi puppy, from its picture, and builds every animation in its pack.

    python3 make_frames.py                 # writes the clips and character.json into the pack
    python3 make_frames.py idle walk       # only rebuilds the clips named
    python3 make_frames.py --showcase      # draws docs/biscuit.png, the picture in the README
    python3 make_frames.py --check         # is Biscuit sitting still the picture? (numbers)
    python3 make_frames.py --parts DIR     # saves every cut-out part and a few stills into DIR, to look at
    python3 make_frames.py --sheet         # also saves sheet.png here: ten frames of every clip built

Biscuit's look is a picture made by the project's author with an AI image generator:
reference.webp, next to this script. Biscuit is a cut-out puppet of that picture. The script
takes the picture off its white paper, cuts it into parts (the head, its mouth and its brows,
each ear, the lick of hair on top, the body, each front leg, each hind paw, the far thigh, the
tail), paints in what each part covered, and then every frame of every clip is those parts moved, turned and bent with the
tools in puppet_art.py, next to it. Sitting still, Biscuit is the picture. What the picture does not
have is painted by the script in the picture's own colours: eyelids, a shut mouth, the hind
legs it stands on to walk, and the things in its clips.

Everything is measured in the picture's own pixels ("units"), from its top-left corner. Each
clip is a function of time that returns a pose; prepare() adds what follows through on springs
(the ears, the lick of hair, the tail); render() draws a pose.

Needs numpy and pillow. This folder starts with "_", so the app does not load anything from it.
"""
import math
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

HERE = Path(__file__).resolve().parent
PACK = HERE.parent
sys.path.insert(0, str(HERE))
import chibi_art as art                                         # noqa: E402
import puppet_art as pa                                         # noqa: E402
from chibi_art import bump, clamp, lerp, ramp, rnd, smooth, spline  # noqa: E402

# ---------------------------------------------------------------- the picture
PICTURE = pa.load(HERE / "reference.webp")
W, H = PICTURE.size                       # 1077 x 992
RGB = np.asarray(PICTURE.convert("RGB"), dtype=np.float32)
PAPER_COLOUR = np.array([255, 255, 255], np.float32)  # the paper the picture is on
LINE = (58, 16, 20)                       # the picture's outline: a very dark red-brown
FEET = (500, 952)                         # the point of the picture that sits on the floor

TINT = 255.0 - RGB.min(axis=2)            # how far each pixel is from white: 0 on the paper
TINT_SMOOTH = pa.blur(TINT, 1)
LUM = 0.3 * RGB[..., 0] + 0.59 * RGB[..., 1] + 0.11 * RGB[..., 2]
YS, XS = np.mgrid[0:H, 0:W]
BORDER = [(x, y) for x in range(0, W, 8) for y in (0, H - 1)] + [(x, y) for y in range(0, H, 8) for x in (0, W - 1)]


def shifted(points, dx, dy):
    return [(x + dx, y + dy) for x, y in points]


def poly(points, soft=0.0):
    """The inside of a polygon, as a mask the size of the picture."""
    return pa.mask_polygon((W, H), points, soft)


def soften(mask, times=1):
    """A yes/no mask with its edge softened over about a pixel (less than pa.feather does)."""
    m = np.asarray(mask, dtype=np.float32)
    for _ in range(times):
        p = np.pad(m, 1, mode="edge")
        m = (p[:-2, 1:-1] + 2 * p[1:-1, 1:-1] + p[2:, 1:-1]) / 4
        p = np.pad(m, 1, mode="edge")
        m = (p[1:-1, :-2] + 2 * p[1:-1, 1:-1] + p[1:-1, 2:]) / 4
    return m


def flood(allowed, seeds):
    """The pixels of the yes/no array `allowed` joined to any of the seed points (through their
    sides, not their corners). It spreads along whole rows and then whole columns at a time,
    over and over until nothing more is reached, which is quick in numpy."""
    allowed = np.asarray(allowed, dtype=bool)
    reached = np.zeros_like(allowed)
    for x, y in seeds:
        x, y = int(min(max(x, 0), allowed.shape[1] - 1)), int(min(max(y, 0), allowed.shape[0] - 1))
        reached[y, x] = allowed[y, x]

    def runs(a):
        # Every unbroken run of allowed pixels along a row gets a number of its own.
        start = a.copy()
        start[:, 1:] &= ~a[:, :-1]
        return np.where(a, np.cumsum(start.ravel()).reshape(a.shape), 0)

    across, down = runs(allowed), runs(allowed.T)
    count = -1
    while True:
        for run, grid in ((across, reached), (down, reached.T)):
            hit = np.zeros(int(run.max()) + 1, dtype=bool)
            hit[run[grid]] = True
            hit[0] = False
            grid |= hit[run]
        now = int(reached.sum())
        if now == count:
            return reached
        count = now


def grown(mask, by):
    return pa.grow(np.asarray(mask, dtype=np.float32), by) > 0.5


def shrunk(mask, by):
    return pa.shrink(np.asarray(mask, dtype=np.float32), by) > 0.5


def moved(a, dy, dx):
    """The array one step over (what is left empty is 0)."""
    out = np.zeros_like(a)
    h, w = a.shape
    ys, yd = (slice(0, h - dy), slice(dy, h)) if dy >= 0 else (slice(-dy, h), slice(0, h + dy))
    xs, xd = (slice(0, w - dx), slice(dx, w)) if dx >= 0 else (slice(-dx, w), slice(0, w + dx))
    out[yd, xd] = a[ys, xs]
    return out


def around(a):
    """The array moved one step each of the eight ways: every pixel's neighbours in turn."""
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            if dy or dx:
                yield moved(a, dy, dx)


def depth_of(mask, most):
    """How many pixels inside the yes/no mask each of its pixels is (1 along its edge), up to
    `most`."""
    image = Image.fromarray((np.asarray(mask) * 255).astype(np.uint8), "L")
    depth = np.zeros(np.asarray(mask).shape, np.float32)
    for _ in range(most):
        depth += np.asarray(image, dtype=np.float32) / 255.0
        image = image.filter(ImageFilter.MinFilter(3))
    return depth


# ---------------------------------------------------------------- off its paper
# The picture is on white paper, and much of Biscuit is white too. Two things tell them apart:
# a flood from the border, which stops at the faintest line; and where the figure is strongly
# coloured, the colour itself. Neither is enough alone. The picture has a pale glow round it,
# and in places a faint line a little way off the figure, which the flood leaves and the colour
# test takes away; and its white fur has only faint lines round it, which the colour test would
# take away and the flood leaves. So the places where white fur meets the paper are marked here,
# by hand, and there the flood decides; everywhere else the colour does.
PAPER = 6.0        # the flood that takes the paper away rises this far above white
STRONG = 130.0     # a colour this far from white is Biscuit's, whatever is round it
TINTED = 60.0      # ... and so is one this far, where a band of it touches such a colour
REACH = 8          # (within this many pixels)
FULL = 0.9         # a pixel this far up the slope to the colour beside it is solid
FADE = (1.0, 1.0, 1.0, 0.8, 0.6, 0.4, 0.2)     # how the soft edge dies away, pixel by pixel outwards

FUR = {   # where white fur meets the paper: a polygon, and how far its edge is feathered
    "head_left": ([(233, 300), (252, 300), (256, 412), (210, 412), (214, 402), (220, 388), (224, 370), (228, 345), (233, 320)], 2),
    "cheek_left": ([(180, 462), (262, 462), (262, 530), (245, 545), (205, 548), (185, 520)], 6),
    "chest_left": ([(252, 575), (335, 575), (345, 640), (335, 700), (318, 745), (290, 745), (252, 700)], 6),
    "chest_right": ([(668, 583), (738, 583), (738, 650), (668, 650)], 6),
    "tail": ([(790, 535), (910, 530), (975, 565), (1012, 625), (1030, 700), (1030, 800), (985, 800), (975, 690), (940, 620),
              (880, 605), (862, 612), (850, 712), (795, 712), (790, 640)], 6),
    "foot_left": ([(185, 797), (266, 797), (278, 810), (300, 840), (310, 937), (185, 937)], 3),
}
# The top of the white blaze, where the head's own line is too faint even for the flood: the
# figure's edge is given outright.
BLAZE_TOP = [(410, 129), (420, 125.5), (430, 122), (445, 119), (455, 118), (470, 117), (485, 117.5), (497, 121), (505, 128),
             (505, 150), (410, 150)]


def slope_top(depth, steps):
    """The tint at the top of the slope each pixel stands on, looking inwards: the most that
    can be reached in `steps` steps, each to a neighbour that is higher and no nearer the
    outside."""
    top = TINT_SMOOTH.copy()
    for _ in range(steps):
        best = top.copy()
        for higher, deeper, theirs in zip(around(TINT_SMOOTH), around(depth), around(top)):
            np.maximum(best, np.where((higher >= TINT_SMOOTH + 0.5) & (deeper >= depth), theirs, 0.0), out=best)
        top = best
    return top


def soft_edge(mask, steps=4):
    """How solid each pixel of the yes/no `mask` is: 1, but for its outermost pixels where they
    are only part of the way up the slope from the paper to a colour (and never less solid than
    the pixels outside them). Also returns the top of each pixel's slope."""
    depth = depth_of(mask, steps + 2)
    top = slope_top(depth, steps)
    a = mask.astype(np.float32)
    edge_ = mask & (depth <= steps) & (TINT_SMOOTH < FULL * top)
    a[edge_] = np.clip(TINT[edge_] / (FULL * top[edge_]), 0.0, 1.0)
    for k in range(2, steps + 2):
        outer = np.zeros_like(a)
        for theirs, nearer in zip(around(a), around(depth)):
            np.maximum(outer, np.where((nearer < depth) & (nearer > 0), theirs, 0.0), out=outer)
        layer = mask & (depth == k)
        a[layer] = np.maximum(a[layer], outer[layer])
    return a, top


def figure_alpha():
    """How much of each pixel is Biscuit (0 to 1)."""
    left = ~pa.flood(TINT_SMOOTH <= PAPER, BORDER)                   # what the flood leaves: the figure and its glow
    fur_soft = np.zeros((H, W), np.float32)
    for points, feather in FUR.values():
        fur_soft = np.maximum(fur_soft, poly(points, soft=feather))
    fur = fur_soft > 0.5
    blaze = poly(BLAZE_TOP)
    # Whatever strong colour encloses (with gaps of a few pixels in its lines closed), and the fur's places.
    strong = left & (TINT_SMOOTH >= STRONG)
    closed = pa.shrink(pa.grow(strong.astype(np.float32), 3), 3) > 0.5
    outside = pa.flood(~(closed | (fur & left) | (blaze > 0.5)), BORDER)
    core = pa.flood(~outside, [(500, 500)])
    # Tinted pixels that touch it, where they make a band and not a thin line (the faint line of
    # glow runs into the figure here and there).
    band = pa.grow(pa.shrink((left & (TINT_SMOOTH >= TINTED)).astype(np.float32), 2), 2) > 0.5
    for _ in range(REACH):
        core |= grown(core, 1) & left & band & (TINT_SMOOTH >= TINTED)
    alpha, top = soft_edge(core)
    # Outside it the slope runs on down, a ring of pixels at a time, never more solid further out.
    reference = np.where(core, top, 0.0)
    done, last = core.copy(), alpha.copy()
    for k in range(1, len(FADE)):
        ring = grown(done, 1) & ~done
        r, inner = np.zeros((H, W), np.float32), np.zeros((H, W), np.float32)
        for theirs_r, theirs_a, theirs_done in zip(around(reference), around(last), around(done.astype(np.float32))):
            np.maximum(r, theirs_r * theirs_done, out=r)
            np.maximum(inner, theirs_a * theirs_done, out=inner)
        a = np.minimum(np.clip(TINT / np.maximum(FULL * r, 1.0), 0.0, 1.0), inner)
        alpha[ring] = (a * FADE[k])[ring]
        reference[ring] = r[ring]
        last = np.where(ring, a, last)
        done |= ring
    # In the fur's places the edge is the flood's own.
    fur_alpha, _ = soft_edge(left, 3)
    alpha = np.maximum(alpha, np.clip(fur_soft * 2.0, 0.0, 1.0) * fur_alpha)
    alpha = np.maximum(alpha, blaze)
    alpha[alpha < 0.02] = 0.0
    alpha[~flood(alpha > 0, [(500, 500)])] = 0.0                     # no specks: Biscuit is one piece
    return alpha


ALPHA = figure_alpha()
SOLID = ALPHA >= 0.999


def carried_on(image, mask, reach=(1, 2, 4, 8, 16)):
    """An RGB array with the colours under `mask` carried on past its edge: for giving the
    figure's soft edge the figure's own colours in place of the paper's that are mixed into it
    there. (Worked out at half the size, which is quicker: these colours are never seen as they
    are, only through a soft edge.)"""
    h, w = mask.shape
    keep = np.asarray(mask) > 0.5
    k = np.pad(keep, ((0, h % 2), (0, w % 2))).astype(np.float32)
    c = np.pad(np.asarray(image, dtype=np.float32), ((0, h % 2), (0, w % 2), (0, 0))) * k[..., None]
    k = k.reshape(k.shape[0] // 2, 2, k.shape[1] // 2, 2).sum(axis=(1, 3))
    c = c.reshape(c.shape[0] // 2, 2, c.shape[1] // 2, 2, 3).sum(axis=(1, 3)) / np.maximum(k, 1.0)[..., None]
    small = pa.fill_in(Image.fromarray(np.clip(np.rint(c), 0, 255).astype(np.uint8), "RGB"), (k > 0).astype(np.float32), reach)
    out = np.asarray(small.convert("RGB"), dtype=np.float32).repeat(2, axis=0).repeat(2, axis=1)[:h, :w].copy()
    out[keep] = np.asarray(image)[keep]
    return out


# The picture with the paper's white taken out of its soft edge.
CLEAN = carried_on(RGB, SOLID)

# ---------------------------------------------------------------- where the parts are
# Read off the picture. Polygons run along the picture's dark lines; the paws and the front
# legs, which are white against orange, are told from what is round them by colour.
# The head's own outline where it lies over each ear (the middle of the line).
HEAD_EDGE_L = [(232, 352), (236, 335), (240, 318), (245, 300), (250, 285), (258, 268), (268, 250), (280, 232), (295, 213),
               (312, 195), (332, 178), (355, 162), (380, 149), (405, 138), (414, 129)]
HEAD_EDGE_R = [(660, 168), (680, 180), (700, 194), (718, 210), (734, 226), (746, 246), (755, 272), (762, 300), (768, 330),
               (773, 360), (778, 390), (782, 404)]
EAR_L_POLY = shifted(HEAD_EDGE_L, -3, -2) + [(418, 100), (418, 0), (140, 0), (140, 360)]
EAR_R_POLY = [(640, 150)] + shifted(HEAD_EDGE_R, 3, -2) + [(800, 412), (960, 412), (960, 0), (640, 0)]
# The lick of hair on top of the head, and the line of the head's top behind it.
TUFT_POLY = [(455, 139.5), (460, 144), (470, 148), (480, 151.5), (490, 154.5), (500, 157), (510, 159), (520, 160), (530, 159.5),
             (540, 157), (550, 152), (558, 145), (564, 136), (568.5, 124), (571, 112), (571, 100), (568, 88), (562, 77), (556, 69),
             (553, 60), (540, 76), (526, 93), (510, 106), (497, 118), (493, 122), (485, 126.5), (475, 131), (465, 135)]
HEAD_TOP = [(485, 117.5), (497, 119.5), (520, 119), (545, 121.5), (568, 128), (590, 133)]
# The lower edge of the head's outline, from its left cheek to its right.
CHIN = [(140, 575), (225, 549), (238, 541), (246, 549), (256, 560), (270, 572), (288, 584), (308, 596), (328, 606), (348, 614),
        (368, 620), (388, 625), (408, 629), (428, 632), (450, 634), (475, 635), (500, 635), (530, 635), (555, 633), (580, 630),
        (600, 626), (620, 621), (640, 615), (660, 608), (678, 601), (692, 597), (704, 593), (716, 588), (728, 583), (745, 588),
        (762, 589), (778, 579), (789, 558), (795, 537), (799, 524), (814, 519), (838, 499), (870, 480)]
# The outline of the haunch where it lies over the tail (the middle of the line), from the top.
HAUNCH_EDGE = [(765, 676), (780, 694), (793, 712), (805, 737), (813, 762), (818, 790), (820, 820), (818, 850), (812, 875),
               (802, 896), (790, 911), (772, 925)]
TAIL_POLY = shifted(HAUNCH_EDGE, 3, 0) + [(760, 945), (1040, 960), (1040, 520), (805, 520), (805, 650), (780, 668)]
# The paws and the front legs: roughly where each is (colour does the rest), and where the dark
# line round it is its own.
FOOT_R_ZONE = [(590, 846), (606, 828), (640, 818), (694, 824), (730, 852), (744, 900), (730, 944), (668, 962), (606, 950), (588, 900)]
FOOT_L_ZONE = [(186, 825), (210, 796), (264, 793), (304, 820), (334, 858), (344, 886), (342, 924), (300, 934), (236, 932), (198, 912),
               (184, 864)]
LEG_R_ZONE = [(497, 842), (505, 830), (520, 824), (540, 819), (560, 815), (580, 812), (604, 812), (610, 840), (610, 880), (604, 916),
              (592, 940), (566, 954), (530, 958), (490, 950), (470, 932), (466, 900), (470, 876), (484, 856)]
LEG_R_LINES = [(497, 846), (520, 846), (520, 920), (575, 920), (600, 900), (612, 900), (604, 944), (566, 958), (530, 960), (488, 952),
               (468, 934), (464, 900), (468, 874), (484, 854)]
LEG_L_ZONE = [(336, 798), (370, 796), (398, 826), (438, 851), (464, 862), (474, 880), (474, 900), (466, 924), (450, 944), (420, 953),
              (378, 953), (344, 944), (328, 924), (326, 894), (334, 874), (336, 850)]
LEG_L_LINES = [(322, 790), (346, 790), (352, 870), (352, 920), (430, 924), (452, 900), (460, 868), (480, 872), (478, 902), (468, 928),
               (452, 948), (420, 957), (376, 957), (340, 948), (324, 926), (322, 894), (330, 872), (326, 830)]
# The far thigh: the orange that shows between the left foot and the chest.
THIGH_POLY = [(300, 740), (317, 744), (320, 770), (325, 800), (330, 830), (335, 855), (338, 872), (332, 890), (330, 935), (240, 935),
              (240, 790)]

# What each part turns about.
NECK = (480.0, 610.0)                     # the head tips about this
EAR_L_ROOT = (322.0, 232.0)               # where each ear joins the head (behind it)
EAR_R_ROOT = (736.0, 282.0)
TUFT_ROOT = (512.0, 152.0)
TAIL_ROOT = (816.0, 812.0)                # where the tail joins the body (behind the haunch)
BODY_BASE = (500.0, 940.0)                # the body swells and settles about its base
SHOULDER_L = (396.0, 792.0)               # the front legs swing about these, under the fur of the chest
SHOULDER_R = (552.0, 792.0)
LEG = 154.0                               # from a front leg's shoulder down to its sole
HEEL_L = (300.0, 872.0)                   # the hind paws wriggle about these
HEEL_R = (688.0, 884.0)

_fig = ALPHA > 0
_R, _G, _B = RGB[..., 0], RGB[..., 1], RGB[..., 2]
PALE = _fig & (_B > 140)                                  # white, cream, lilac, and the blue of its rim light
PAD = _fig & (_R > 150) & (_G < 120) & (_B > 60) & (_R - _G > 80)   # the pink of its pads
DARK = _fig & (LUM < 95)


def whole(mask):
    """A yes/no mask with its holes filled in."""
    return ~flood(~mask, BORDER)


def more(mask, by=2):
    """A part that lies over another, a little larger: enough to take the whole of its own
    outline with it, soft edge and all, so that no ghost of the line stays behind on the part
    beneath when it moves."""
    return grown(mask, by) & _fig


def by_colour(zone, seed, lines=None, reach=7, also=None):
    """A pale part on a darker ground: the pale pixels joined to `seed` inside the polygon
    `zone`, holes filled, and the dark line beside them (inside `zone` and the polygon `lines`)."""
    z = poly(zone) > 0.5
    part = whole(flood((PALE | also if also is not None else PALE) & z, [seed]))
    where = z if lines is None else (z | (poly(lines) > 0.5))
    return part | (grown(part, reach) & DARK & where)


FOOT_R = more(by_colour(FOOT_R_ZONE, (690, 870), also=PAD))
FOOT_L = more(by_colour(FOOT_L_ZONE, (280, 870), also=PAD))
LEG_R = more(by_colour(LEG_R_ZONE, (540, 890), lines=LEG_R_LINES)) & ~FOOT_R
LEG_L = more(by_colour(LEG_L_ZONE, (400, 900), lines=LEG_L_LINES))
FOOT_L &= ~LEG_L
EAR_L = _fig & (poly(EAR_L_POLY) > 0.5)
EAR_R = _fig & (poly(EAR_R_POLY) > 0.5)
TAIL = _fig & (poly(TAIL_POLY) > 0.5)
TUFT = more(_fig & (poly(TUFT_POLY) > 0.5), 1)
_above_chin = poly(CHIN + [(870, 0), (140, 0)]) > 0.5
HEAD = more(_fig & _above_chin & ~EAR_L & ~EAR_R & ~TAIL) & ~TAIL & ~TUFT
EAR_L &= ~HEAD & ~TUFT
EAR_R &= ~HEAD & ~TUFT
THIGH = _fig & (poly(THIGH_POLY) > 0.5) & ~FOOT_L & ~LEG_L & ~HEAD & ~(PALE & (YS < 770))
TORSO = _fig & ~(HEAD | TUFT | EAR_L | EAR_R | TAIL | THIGH | FOOT_L | FOOT_R | LEG_L | LEG_R)


def share_out(parts, among=None, steps=24):
    """`parts` are yes/no masks. Every pixel of the yes/no mask `among` that none of them has
    goes to the part nearest it. Returns the new masks."""
    label = np.zeros((H, W), np.int32)
    for i, m in enumerate(parts, 1):
        label[m] = i
    todo_all = among & (label == 0)
    for _ in range(steps):
        todo = todo_all & (label == 0)
        if not todo.any():
            break
        best = np.zeros_like(label)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            best = np.maximum(best, np.roll(label, (dy, dx), axis=(0, 1)))
        label[todo] = best[todo]
    return [label == i for i in range(1, len(parts) + 1)]


# What is left of the body after the cuts has a few slivers of the other parts' outlines in
# it, away from the body itself: each goes to the part it lies against.
_body = flood(TORSO, [(500, 720)])
HEAD, TUFT, EAR_L, EAR_R, TAIL, THIGH, TORSO, FOOT_L, FOOT_R, LEG_L, LEG_R = share_out(
    [HEAD, TUFT, EAR_L, EAR_R, TAIL, THIGH, _body, FOOT_L, FOOT_R, LEG_L, LEG_R], among=_fig & SOLID)


def share_soft_edge(parts):
    """`parts` are yes/no masks that between them hold every solid pixel of the figure once.
    Returns them with the figure's soft outside edge shared out afresh: each soft pixel goes to
    the part whose solid pixels it touches (so that every pixel of that edge is drawn once)."""
    return share_out([m & SOLID for m in parts], among=_fig)


HEAD, TUFT, EAR_L, EAR_R, TAIL, THIGH, TORSO, FOOT_L, FOOT_R, LEG_L, LEG_R = share_soft_edge(
    [HEAD, TUFT, EAR_L, EAR_R, TAIL, THIGH, TORSO, FOOT_L, FOOT_R, LEG_L, LEG_R])

# ---------------------------------------------------------------- cutting, filling in, painting


def fill_from(image, known, region, reach=(2, 4, 8, 16, 32, 64), even=3):
    """The RGB array `image` with the pixels of `region` painted in from the pixels of `known`
    nearest them (blended, further and further off), and then evened out a little (over `even`
    pixels), which takes out the bands that leaves. Returns a new array."""
    ys, xs = np.nonzero(region)
    if len(xs) == 0:
        return image.copy()
    room = 2 * max(reach)
    x0, y0 = max(int(xs.min()) - room, 0), max(int(ys.min()) - room, 0)
    x1, y1 = min(int(xs.max()) + room + 1, W), min(int(ys.max()) + room + 1, H)
    here = region[y0:y1, x0:x1]
    source = known[y0:y1, x0:x1] & ~here
    crop = Image.fromarray(np.clip(np.rint(image[y0:y1, x0:x1]), 0, 255).astype(np.uint8), "RGB")
    got = np.asarray(pa.fill_in(crop, source.astype(np.float32), reach).convert("RGB"), dtype=np.float32)
    if even:
        weight = (here | source).astype(np.float32)
        smoothed = pa.blur(got * weight[..., None], even) / np.maximum(pa.blur(weight, even), 1e-3)[..., None]
        # (Not right at the edge, where it has to run on from what is beside it.)
        deep = np.clip((pa.blur(here.astype(np.float32), 3) - 0.55) * 4, 0, 1)[..., None]
        got = got * (1 - deep) + smoothed * deep
    out = image.copy()
    out[y0:y1, x0:x1][here] = got[here]
    return out


def lay(image, paint, clip=None, alpha=1.0):
    """Lays what was drawn on a pa.Paint over the RGB array `image`, in place (only inside
    `clip`, a mask, if one is given)."""
    k = paint.k
    layer = np.asarray(paint.image.reduce(k), dtype=np.float32)
    x0, y0 = int(round(paint.box[0])), int(round(paint.box[1]))
    h, w = layer.shape[:2]
    a = layer[..., 3:4] / 255.0 * alpha
    if clip is not None:
        a = a * np.asarray(clip, dtype=np.float32)[y0:y0 + h, x0:x0 + w, None]
    image[y0:y0 + h, x0:x0 + w] = image[y0:y0 + h, x0:x0 + w] * (1 - a) + layer[..., :3] * a


def brush(paint, points, colour, width, width_end=None, taper=0.0, taper_end=None, alpha=1.0, curved=True):
    """A stroke along the points on a pa.Paint: `width` wide at the start and `width_end` at the
    end, drawn out to a point over the first `taper` and the last `taper_end` of its length."""
    path = spline(points, closed=False, n=8) if curved and len(points) > 2 else list(points)
    shape = art.ribbon(path, width, width_end, taper, taper_end)
    if shape:
        paint.polygon(shape, colour, alpha)
    return paint


def cut(image, mask, pivot=None, name=""):
    """A part: the pixels of the RGB array `image` under `mask` (0 to 1), cropped to what is
    there. (Like pa.Part.cut, for a picture that is an array of numbers.)"""
    ys, xs = np.nonzero(mask > 0.004)
    if len(xs) == 0:
        raise ValueError(f"the mask for '{name}' covers nothing")
    room = 12
    x0, y0 = max(int(xs.min()) - room, 0), max(int(ys.min()) - room, 0)
    x1, y1 = min(int(xs.max()) + room + 1, mask.shape[1]), min(int(ys.max()) + room + 1, mask.shape[0])
    data = np.dstack([image[y0:y1, x0:x1], np.asarray(mask[y0:y1, x0:x1], dtype=np.float32) * 255.0])
    return pa.Part(Image.fromarray(np.clip(np.rint(data), 0, 255).astype(np.uint8), "RGBA"), (x0, y0), pivot, name)


def edge(mask):
    """A part's mask made ready for cutting: soft where it lies against another part, and along
    the outside of the figure exactly as soft as the figure is (each pixel of that soft outside
    edge goes to one part only, so the edge is the picture's own)."""
    mine = np.asarray(mask, dtype=bool)
    return np.where(SOLID, np.where(mine, soften(mine | ~SOLID), soften(mine)), mine * ALPHA)


def inside(mask, by=1):
    """The pixels of a part that lies on top, all but its outermost ring. Only there is the part
    beneath painted afresh: under the top part's soft edge it keeps the picture's own pixels,
    so that with everything in its place the picture is exactly as it was."""
    return shrunk(mask, by)


def tucked(mask, *over):
    """A part's mask (what can be seen of it in the picture) carried on two pixels under the
    parts that lie on top of it, wherever they touch, so that the soft edge of the part on top
    always has something beneath it."""
    on_top = np.zeros_like(mask)
    for m in over:
        on_top |= m
    return mask | (grown(mask, 2) & on_top & SOLID)


def under(mask, top, reach):
    """Where a part that lies beneath runs on under the part on top of it: the solid pixels of
    `top` within `reach` of `mask`."""
    return grown(mask, reach) & top & SOLID


# -- the head: carried on behind the lick of hair, with the line of its top
_head_line = poly(shifted(HEAD_TOP, 0, -2.5) + [(590, 200), (485, 200)]) > 0.5      # below the middle of the line of its top
_under_tuft = TUFT & SOLID & _head_line
_new = _under_tuft & inside(TUFT)
# (The blaze is white up to a line from (490, 120) to (497, 165); beyond it the head is orange.)
_blaze_side = poly([(400, 100), (489, 100), (490, 120), (497, 165), (400, 165)], soft=2)[..., None]
_white = fill_from(CLEAN, HEAD & SOLID & (LUM > 215) & (XS < 500), _new, reach=(2, 4, 8, 16, 32))
_orange = fill_from(CLEAN, HEAD & SOLID & ~PALE & (LUM > 110) & (XS > 480) & (YS < 200), _new, reach=(2, 4, 8, 16, 32, 64))
_head = CLEAN.copy()
_head[_new] = (_white * _blaze_side + _orange * (1 - _blaze_side))[_new]
_p = pa.Paint((470, 100, 600, 150))
brush(_p, HEAD_TOP, LINE, 4.5, alpha=0.85)
lay(_head, _p, clip=_new)
HEAD_ALL = tucked(HEAD, TUFT) | _under_tuft

# -- the ears: each carried on behind the head
_ears = CLEAN.copy()
_ear_under = {}
for _key, _ear in (("l", EAR_L), ("r", EAR_R)):
    _u = under(_ear, HEAD, 40)
    # (Painted from the ear's own colours a little way off: right beside the head the ear is in
    # the shadow of the head's outline, and that would paint what is hidden dark.)
    _ears = fill_from(_ears, _ear & SOLID & ~grown(HEAD, 6) & (LUM > 80), _u & inside(HEAD), reach=(4, 8, 16, 32, 64), even=3)
    _ear_under[_key] = _u
EAR_L_ALL = tucked(EAR_L, HEAD) | _ear_under["l"]
EAR_R_ALL = tucked(EAR_R, HEAD) | _ear_under["r"]

# -- the tail: carried on behind the haunch
# (Its root is rounded off inside the body, so that when the tail swings what comes out from
# behind the haunch has a round end and not the haunch's own shape.)
TAIL_STUMP = [(800, 708), (782, 728), (770, 760), (765, 800), (768, 842), (778, 878), (796, 912), (860, 912), (860, 708)]
_u = under(TAIL, TORSO, 44) & (poly(TAIL_STUMP) > 0.5)
_tail = fill_from(CLEAN, TAIL & SOLID, _u & inside(TORSO), reach=(2, 4, 8, 16, 32, 64), even=3)
TAIL_ALL = tucked(TAIL, TORSO) | _u

# -- the body: the fur of its chest carried on up under the head, and its haunch round behind
# the paw that lies against it
_chin_part = [p for p in CHIN if 250 <= p[0] <= 710]
_under_head = HEAD & SOLID & (poly(_chin_part + shifted(_chin_part, 0, -80)[::-1]) > 0.5)
_new = _under_head & inside(HEAD)
_torso = fill_from(CLEAN, TORSO & SOLID & (YS < 700) & (LUM > 120), _new, reach=(2, 4, 8, 16, 32, 64), even=5)
HAUNCH_ARC = [(634, 822), (633, 850), (638, 878), (650, 903), (668, 923), (692, 936), (718, 941), (745, 937)]   # its outline, where the paw hides it
_haunch_side = poly(shifted(HAUNCH_ARC, -3.5, 0) + [(760, 940), (760, 815)]) > 0.5
_under_foot = FOOT_R & SOLID & _haunch_side
# The haunch is lit from above: its colour down its middle, read off the picture beside the paw.
_down = np.interp(YS, [800, 830, 860, 885, 905, 925, 945], np.arange(7))
_shades = np.array([(241, 142, 27), (233, 125, 22), (221, 109, 18), (201, 89, 14), (177, 63, 10), (151, 43, 9), (135, 30, 8)], np.float32)
_lit = np.stack([np.interp(_down, np.arange(7), _shades[:, c]) for c in range(3)], axis=2)
_lit = _lit * (1.0 - 0.28 * np.clip((XS - 690) / 50.0, 0, 1) ** 2)[..., None]            # darker towards its right, as the picture has it


def _with_haunch(image, where):
    """The body's picture with its haunch painted in over the pixels `where`: its colour, the
    shade just inside its outline, and the outline."""
    out = image.copy()
    out[where] = _lit[where]
    p = pa.Paint((610, 800, 770, 960))
    brush(p, shifted(HAUNCH_ARC, 4, -3)[3:], (104, 30, 10), 16.0, alpha=0.4)
    p.soften(5)
    brush(p, HAUNCH_ARC, LINE, 7.0)
    lay(out, p, clip=where)
    return out


# With no trace of the paw, for when it is up on its legs: the shadow the paw casts on the
# haunch goes too, and the new paint runs softly into the picture's.
_patch = grown(_under_foot, 24) & (TORSO | FOOT_R) & SOLID & _haunch_side & (poly(shifted(HAUNCH_EDGE, -9, 0) + [(600, 940), (600, 676)]) > 0.5)
_soft = np.clip(pa.blur(_patch.astype(np.float32), 9) * 2.0 - 0.6, 0, 1)[..., None]
_torso_up = _with_haunch(_torso * (1 - _soft) + _lit * _soft, grown(_under_foot, 3) & (TORSO | FOOT_R) & SOLID & grown(FOOT_R, 1))
_torso = _with_haunch(_torso, _under_foot & inside(FOOT_R))
TORSO_ALL = tucked(TORSO, HEAD, FOOT_R) | _under_head | _under_foot

# -- the far thigh: carried on under the paw in front of it
_u = under(THIGH, FOOT_L, 30)
_thigh = fill_from(CLEAN, THIGH & SOLID & (LUM > 70), _u & inside(FOOT_L), reach=(2, 4, 8, 16, 32), even=4)
THIGH_ALL = tucked(THIGH, FOOT_L, TORSO, LEG_L) | _u

# -- the front legs: each carried on up under the fur of the chest, and the right one's own
# edge where the paw beside it hides it
LEG_L_TOP = [(338, 798), (372, 798), (400, 830), (440, 855), (466, 866), (470, 820), (452, 780), (410, 756), (356, 756), (338, 772)]
LEG_R_TOP = [(497, 842), (505, 832), (520, 826), (540, 821), (560, 817), (580, 814), (604, 812), (603, 790), (600, 770), (586, 762),
             (532, 766), (500, 792)]
LEG_R_EDGE = [(600, 770), (603, 790), (604, 812), (604, 840), (603, 880), (598, 912), (588, 934), (572, 946)]
_legs = CLEAN.copy()
_top_l = TORSO & SOLID & (poly(LEG_L_TOP) > 0.5)
_legs = fill_from(_legs, LEG_L & SOLID & (LUM > 150) & (YS < 880), _top_l & inside(TORSO), reach=(4, 8, 16, 32, 64), even=6)
_top_r = TORSO & SOLID & (poly(LEG_R_TOP) > 0.5)
_legs = fill_from(_legs, LEG_R & SOLID & (LUM > 150) & (YS < 880), _top_r & inside(TORSO), reach=(4, 8, 16, 32, 64), even=6)
_edge_r = FOOT_R & SOLID & (poly(shifted(LEG_R_EDGE, 3.5, 0) + [(540, 950), (540, 770)]) > 0.5)
_new = (_edge_r & inside(FOOT_R)) | (_top_r & inside(TORSO))
_legs = fill_from(_legs, LEG_R & SOLID & (LUM > 150), _edge_r & inside(FOOT_R), reach=(2, 4, 8, 16, 32), even=3)
_p = pa.Paint((560, 750, 620, 960))
brush(_p, LEG_R_EDGE, LINE, 7.0)
lay(_legs, _p, clip=_new)
LEG_L_ALL = tucked(LEG_L, TORSO, LEG_R) | _top_l      # (the two legs touch at the bottom of the gap between them)
LEG_R_ALL = tucked(LEG_R, TORSO, FOOT_R) | _top_r | _edge_r

# -- the left hind paw: carried on a little way behind the front leg
_u = under(FOOT_L, LEG_L, 14)
_feet = fill_from(CLEAN, FOOT_L & SOLID & (LUM > 120), _u & inside(LEG_L), reach=(2, 4, 8, 16), even=3)
FOOT_L_ALL = tucked(FOOT_L, LEG_L) | _u

# -- the belly: what shows behind the front legs when they lift, down to where it would leave
# the floor if Biscuit stood up. The picture shows only the dark gap between the legs; the
# rest is painted in that gap's colour.
BELLY_POLY = [(350, 800), (650, 800), (650, 866), (612, 884), (540, 896), (470, 901), (400, 896), (356, 886)]
BELLY_LINE = [(356, 886), (400, 896), (470, 901), (540, 896), (612, 884), (650, 866)]
BELLY_COLOUR, BELLY_DEEP = (96, 44, 74), (62, 24, 60)
GAP = TORSO & SOLID & (poly([(452, 862), (488, 862), (488, 908), (452, 908)]) > 0.5) & (LUM < 120)     # the gap between the legs
_belly = CLEAN.copy()
_shape = poly(BELLY_POLY) > 0.5
_ramp = np.clip((YS - 800) / 100.0, 0, 1)[..., None]
_painted = np.array(BELLY_COLOUR, np.float32) * (1 - _ramp) + np.array(BELLY_DEEP, np.float32) * _ramp
_new = _shape & ~grown(GAP, 3)            # (round the gap it keeps the picture's own pixels, which show through the soft edges there)
_belly[_new] = _painted[_new]
_p = pa.Paint((330, 790, 660, 910))
brush(_p, BELLY_LINE, LINE, 7.0)
lay(_belly, _p, clip=_new)
# (Nothing of it but the gap shows while Biscuit sits still; and it runs on a little way under
# everything round the gap, so that its soft edge is never seen.)
_round = LEG_L | LEG_R | FOOT_R | TORSO
BELLY_ALL = (_shape & shrunk(_round, 1)) | GAP | (grown(GAP, 3) & _round & SOLID)
TORSO &= ~GAP
TORSO_ALL &= ~GAP

# ---------------------------------------------------------------- the face
# At rest the picture's face is untouched. What it can do besides is painted here, once: each
# eye half shut, shut, smiling or screwed up (the fur of the face carried on over the eye, and
# the lid's line drawn on that in the colour of the eye's own outline); its two brows, which are
# parts of their own so that they can lift and tip; and its mouth, which is a part of its own
# over a chin with no mouth in it, so that it can shut.
LASH = (14, 6, 8)
EYES = {  # the middle of each eye, half its width and height, how far it leans, which side its outer corner is on,
          # and the line under it where the orange of the face meets the white of the cheek
    "l": dict(cx=344.0, cy=334.0, rx=67.0, ry=80.0, lean=5.0, side=-1,
              cheek=[(230, 424), (262, 413), (290, 410), (330, 412), (360, 411), (372, 406), (380, 398), (388, 390), (398, 382),
                     (410, 375), (420, 370), (440, 363), (470, 352)]),
    "r": dict(cx=616.0, cy=361.0, rx=80.0, ry=82.0, lean=-5.0, side=1,
              cheek=[(495, 370), (514, 384), (524, 392), (532, 400), (540, 408), (548, 416), (558, 424), (570, 431), (586, 438),
                     (610, 441), (650, 441), (684, 443), (700, 447), (712, 451), (750, 462)]),
}


def _eye_shape(e, more_by=0.0):
    return poly(art.oval(e["cx"], e["cy"], e["rx"] + more_by, e["ry"] + more_by, e["lean"])) > 0.5


_eyes_wide = {k: _eye_shape(e, 7.0) for k, e in EYES.items()}
_both_eyes = _eyes_wide["l"] | _eyes_wide["r"]
# The face with no eyes in it: orange above the line under each eye, white below it.
_fur_orange = fill_from(_head, HEAD & SOLID & ~grown(_both_eyes, 3) & ~PALE & (LUM > 100), _both_eyes, even=5)
_fur_white = fill_from(_head, HEAD & SOLID & ~grown(_both_eyes, 3) & (LUM > 205), _both_eyes, even=5)
_no_eyes = _head.copy()
for _k, _e in EYES.items():
    _orange_side = poly(_e["cheek"] + [(_e["cheek"][-1][0], 150), (_e["cheek"][0][0], 150)], soft=2.5)[..., None]
    _m = _eyes_wide[_k]
    _no_eyes[_m] = (_fur_orange * _orange_side + _fur_white * (1 - _orange_side))[_m]


def _eye_point(e, s, v):
    """A point of an eye: s runs from -1 at its outer corner to 1 at its inner one, v from -1
    at its top to 1 at its bottom."""
    x, y = -e["side"] * s * e["rx"], v * e["ry"]
    a = math.radians(e["lean"])
    return (e["cx"] + x * math.cos(a) - y * math.sin(a), e["cy"] + x * math.sin(a) + y * math.cos(a))


def _lid(key, kind):
    """One eye in another state, as a part to lay over the head."""
    e = EYES[key]
    image = _no_eyes.copy()
    wide = _eyes_wide[key]
    box = (int(e["cx"] - 1.6 * e["rx"]), int(e["cy"] - 1.5 * e["ry"]), int(e["cx"] + 1.6 * e["rx"]), int(e["cy"] + 1.5 * e["ry"]))
    p = pa.Paint(box)
    steps = [i / 10 - 1 for i in range(21)]

    def arc(v_of_s, w, w_end=None, taper=0.3, reach=0.96):
        brush(p, [_eye_point(e, reach * s, v_of_s(s)) for s in steps], LASH, w, w_end, taper=taper, taper_end=taper, curved=False)

    mask = wide
    if kind == "closed":                  # asleep, or the middle of a blink: a curve that hangs down, with two lashes
        arc(lambda s: 0.26 + 0.30 * (1 - s * s), 19.0, taper=0.35)
        for s0, v0, s1, v1 in ((-0.84, 0.36, -1.10, 0.52), (-0.60, 0.48, -0.80, 0.72)):
            brush(p, [_eye_point(e, s0, v0), _eye_point(e, s1, v1)], LASH, 10.0, 2.0, taper_end=0.6)
    elif kind == "happy":                 # a smile: a curve that arches up
        arc(lambda s: 0.34 - 0.52 * (1 - s * s) ** 0.9, 20.0, taper=0.35)
    elif kind == "squint":                # screwed up tight: > <
        brush(p, [_eye_point(e, -0.84, -0.42), _eye_point(e, 0.52, 0.10), _eye_point(e, -0.84, 0.58)], LASH, 18.0, taper=0.25,
              taper_end=0.25, curved=False)
    elif kind == "half":                  # the lid half way down: the top of the eye is covered
        def line(s):
            return -0.06 - 0.10 * (1 - s * s)
        arc(line, 18.0, taper=0.12, reach=1.0)
        above = poly([_eye_point(e, s, line(s) + 0.03) for s in (-1.6, *steps, 1.6)] + [_eye_point(e, 1.6, -1.6), _eye_point(e, -1.6, -1.6)])
        mask = wide & (above > 0.5)
        image = np.where(mask[..., None], image, _head)        # below the lid the eye is the picture's
    lay(image, p)
    return cut(image, soften(grown(wide, 5), 3), NECK, f"{kind}_{key}")


LIDS = {(kind, key): _lid(key, kind) for kind in ("half", "closed", "happy", "squint") for key in ("l", "r")}

# The brows: two dark marks over the eyes.
BROWS = {"l": (378.0, 207.0), "r": (620.0, 225.0)}
_brow_masks = {}
for _k, (_x, _y) in BROWS.items():
    _zone = ((XS - _x) / 48.0) ** 2 + ((YS - _y) / 38.0) ** 2 < 1
    _brow_masks[_k] = grown(whole(flood(_zone & HEAD & (LUM < 95), [(_x, _y)])), 4)
_brows = _brow_masks["l"] | _brow_masks["r"]
_head = fill_from(_head, HEAD & SOLID & ~grown(_brows, 3) & ~PALE & (LUM > 100), inside(_brows), reach=(2, 4, 8, 16, 32), even=4)
_no_eyes = np.where(inside(_brows)[..., None], _head, _no_eyes)
brow_l = cut(CLEAN, soften(_brow_masks["l"], 2), BROWS["l"], "brow_l")
brow_r = cut(CLEAN, soften(_brow_masks["r"], 2), BROWS["r"], "brow_r")
for _key, _part in LIDS.items():          # (the lids were cut before the brows came off the head: take them off the lids too)
    _x0, _y0 = int(_part.origin[0]), int(_part.origin[1])
    _a = np.asarray(_part.image, dtype=np.float32)
    _h, _w = _a.shape[:2]
    _b = inside(_brows)[_y0:_y0 + _h, _x0:_x0 + _w]
    _a[..., :3][_b] = _head[_y0:_y0 + _h, _x0:_x0 + _w][_b]
    LIDS[_key] = _part.with_image(Image.fromarray(np.clip(np.rint(_a), 0, 255).astype(np.uint8), "RGBA"))

# The mouth: everything below the line of the muzzle that is not white (its dark inside, its
# tongue, its own outline). It is hinged along that line: shut, there is only the line.
MOUTH_ZONE = [(396, 499), (410, 502), (428, 500), (440, 492), (444, 484), (448, 492), (460, 500), (480, 505), (500, 507), (520, 506),
              (538, 502), (552, 495), (562, 500), (558, 522), (550, 546), (538, 570), (523, 591), (504, 604), (480, 610), (455, 608),
              (430, 597), (411, 579), (400, 553), (394, 524), (392, 502)]
MOUTH_HINGE = (476.0, 500.0)
_zone = poly(MOUTH_ZONE) > 0.5
MOUTH = more(whole(flood(HEAD & SOLID & _zone & ~(PALE & (LUM > 150)), [(466, 548)])), 2) & grown(_zone, 2)
_head = fill_from(_head, HEAD & SOLID & ~grown(MOUTH, 4) & (LUM > 140) & (YS > 480), inside(MOUTH), reach=(4, 8, 16, 32, 64), even=6)
_no_eyes = np.where(inside(MOUTH)[..., None], _head, _no_eyes)
mouth = cut(CLEAN, soften(MOUTH), MOUTH_HINGE, "mouth")


# ---------------------------------------------------------------- the parts
head = cut(_head, edge(HEAD_ALL), NECK, "head")
tuft = cut(CLEAN, edge(TUFT), TUFT_ROOT, "tuft")
ear_l = cut(_ears, edge(EAR_L_ALL), EAR_L_ROOT, "ear_l")
ear_r = cut(_ears, edge(EAR_R_ALL), EAR_R_ROOT, "ear_r")
tail = cut(_tail, edge(TAIL_ALL), TAIL_ROOT, "tail")
torso = cut(_torso, edge(TORSO_ALL), BODY_BASE, "torso")
torso_up = cut(_torso_up, edge(TORSO_ALL), BODY_BASE, "torso_up")
thigh = cut(_thigh, edge(THIGH_ALL), BODY_BASE, "thigh")
belly = cut(_belly, soften(BELLY_ALL) * SOLID, BODY_BASE, "belly")     # (it leaves the figure's soft outside edge to the parts over it)
leg_l = cut(_legs, edge(LEG_L_ALL), SHOULDER_L, "leg_l")
leg_r = cut(_legs, edge(LEG_R_ALL), SHOULDER_R, "leg_r")
foot_l = cut(_feet, edge(FOOT_L_ALL), HEEL_L, "foot_l")
foot_r = cut(CLEAN, edge(FOOT_R), HEEL_R, "foot_r")
# The hind legs it stands on, which the picture (where it sits on them) does not show: the
# front legs again. The near one stands where the paw it sat on was, in front of the haunch,
# white up to where its own fur begins as the front leg's is; the far one, a little smaller and
# in the body's shade, shows behind the belly.
HIND_SIZE_NEAR, HIND_SIZE_FAR = 1.0, 0.86
HIND_NEAR_AT = (674.0, 937.0)             # where each hind paw stands (the middle of its sole), Biscuit up on its legs
HIND_FAR_AT = (646.0, 927.0)
SOLE_L, SOLE_R = (398.0, 946.0), (536.0, 949.0)       # the middle of each front paw's sole
# (The front leg with no trace of the paw that lay against it, and its upper edge soft: fur, with no line.)
_whole_leg = LEG_R | (grown(_edge_r, 3) & (FOOT_R | LEG_R) & SOLID & (poly(shifted(LEG_R_EDGE, 3.5, 0) + [(540, 950), (540, 770)]) > 0.5))
_sock_image = fill_from(_legs, LEG_R & SOLID & (LUM > 150), _whole_leg & ~LEG_R, reach=(2, 4, 8, 16, 32), even=3)
_p = pa.Paint((560, 750, 620, 960))
brush(_p, LEG_R_EDGE, LINE, 7.0)
lay(_sock_image, _p, clip=_whole_leg & (XS > 590))
_top = 842.0 - (XS - 497.0) * (30.0 / 107.0)                                          # where its white begins, across it
_fade = np.clip((YS - _top - 4.0) / 34.0, 0.0, 1.0)
_sock = edge(_whole_leg) * (_fade * _fade * (3 - 2 * _fade))                           # it comes out of the haunch's fur with no edge
hind_near = cut(_sock_image, _sock, SOLE_R, "hind_near")
hind_far = pa.Part(leg_l.image, leg_l.origin, SOLE_L, "hind_far").tinted(multiply=(0.80, 0.74, 0.80))

# ---------------------------------------------------------------- soft parts: the ears, the lick of hair, the tail
_warped = {}


def flopped(part, root, angle, near, far, cells=14):
    """A part bent over about `root`: turned `angle` degrees (clockwise) at `far` units from
    the root and beyond, not at all within `near`, and smoothly more in between. So an ear
    flops from its tip, a tail curls, and where they join the head or the body nothing moves."""
    if abs(angle) < 0.05:
        return part
    key = (part.name, round(angle * 4))
    if key not in _warped:
        if len(_warped) > 4000:
            _warped.clear()
        a_full = math.radians(key[1] / 4)
        rx, ry = root

        def source(x, y):
            dx, dy = x - rx, y - ry
            a = -a_full * smooth(math.hypot(dx, dy), near, far)
            c, s = math.cos(a), math.sin(a)
            return (rx + dx * c - dy * s, ry + dx * s + dy * c)

        reach = max(math.hypot(cx - rx, cy - ry) for cx in (part.box[0], part.box[2]) for cy in (part.box[1], part.box[3]))
        _warped[key] = part.warped(source, pad=int(reach * abs(a_full)) + 4, cells=cells)
    return _warped[key]


RISE = 30.0                               # how far its hind end comes up when it stands


def risen(part, amount):
    """The body with its hind end raised `amount` units, as when Biscuit is up on its legs: the
    chest stays where it is, the haunch comes up whole, and the flank between them stretches."""
    if amount < 0.5:
        return part
    key = (part.name, "risen", round(amount))
    if key not in _warped:
        _warped[key] = part.warped(lambda x, y: (x, y + key[2] * smooth(x, 596.0, 634.0)), pad=int(key[2]) + 2, cells=8)
    return _warped[key]


# ---------------------------------------------------------------- one frame
VIEW = (-1100.0, -1480.0, 2200.0, 1560.0)   # left, top, width, height of the scene, in units from the feet
DENSITY = 0.26                            # saved pixels per unit: the picture is about four times the size of a frame

BASE = dict(
    x=0.0, y=0.0,                         # where it sits, from its usual place (units; up is negative)
    lean=0.0, pivot=None,                 # the whole of it turned (degrees, clockwise), about its feet or about `pivot`
    squash=0.0,                           # squashed down and out, about the floor (0.1: a tenth shorter)
    width=1.0,                            # its width: a card turn squeezes this through 0 (-1: turned round)
    breath=0.0,                           # the body swollen with a breath, 0 to 1
    stand=0.0,                            # 0 sitting, as in the picture; 1 up on all four legs
    down=0.0,                             # 0 sitting; 1 lying down, its body sunk to the floor
    head=0.0, nod=0.0, head_x=0.0,        # the head tipped about the neck (degrees), sunk (units) and moved across
    ear_l=0.0, ear_r=0.0,                 # each ear flopped outwards and down (degrees at its tip; negative: pricked up and in)
    tuft=0.0,                             # the lick of hair swept over (degrees at its tip, clockwise)
    tail=0.0, curl=0.0,                   # the tail turned about its root (degrees, clockwise: down), and its tip curled further
    leg_l=(0.0, 0.0, 0.0), leg_r=(0.0, 0.0, 0.0),    # each front leg: its paw carried across (units; left is negative) and lifted,
                                          # the leg leaning from its shoulder; and the whole leg turned about the shoulder (degrees)
    foot_l=(0.0, 0.0, 0.0), foot_r=(0.0, 0.0, 0.0),  # each hind paw, sitting: moved (across, down) and turned about its heel
    hind_l=(0.0, 0.0, 0.0), hind_r=(0.0, 0.0, 0.0),  # each hind paw, standing (far one first): moved and turned about its sole
    eyes="open",                          # or "half", "closed", "happy", "squint"; or a pair (left, right)
    brow_l=(0.0, 0.0, 0.0), brow_r=(0.0, 0.0, 0.0),  # each brow moved (across, down) and turned
    mouth=1.0,                            # how far open: 1 as in the picture (panting), 0 shut, more than 1 wide
    still=0.0,                            # 1: nothing stirs on its springs (so that a clip can come round to the picture itself)
    behind=(), before=(),                 # other things to draw, behind it and in front (see things())
)


def rig(pose):
    """Where a pose puts each part: a matrix for the floor ("stand"), the whole figure ("root"),
    the body ("chest"), the head ("neck"), and so on."""
    p = {**BASE, **pose}
    q = p["squash"]
    pivot = FEET if p["pivot"] is None else p["pivot"]
    # (Edge on in a card turn it keeps a sliver of its width: pa.Scene cannot draw a part of no width.)
    width = p["width"] if abs(p["width"]) > 0.03 else math.copysign(0.03, p["width"])
    stand = pa.move(p["x"], p["y"]) @ pa.scale(width, 1.0, about=FEET)
    root = stand @ pa.turn(p["lean"], pivot) @ pa.scale(1 + 0.6 * q, 1 - q, about=FEET)
    chest = root @ pa.scale(1 + 0.06 * p["down"] + 0.012 * p["breath"], 1 - 0.30 * p["down"] + 0.010 * p["breath"], about=BODY_BASE)
    neck = root @ pa.move(p["head_x"], p["nod"] - 4.0 * p["breath"]) @ pa.turn(p["head"], NECK)
    rise = RISE * p["stand"]

    def limb(key, about):
        dx, dy, a = p[key]
        return root @ pa.move(dx, dy) @ pa.turn(a, about)

    def front(key, shoulder):
        # The paw goes across and up, and the shoulder stays where it is under the fur of the
        # chest: the leg leans (a shear) and shortens. Its sole stays flat.
        reach, lift, a = p[key]
        return root @ pa.turn(a, shoulder) @ pa.shear(reach / LEG, about=shoulder) @ pa.scale(1.0, 1.0 - lift / LEG, about=shoulder)

    def hind(key, at, size, sole):
        dx, dy, a = p[key]
        return root @ pa.move(at[0] + dx - sole[0], at[1] + dy - sole[1]) @ pa.turn(a, sole) @ pa.scale(size, about=sole)

    return dict(
        stand=stand, root=root, chest=chest, neck=neck, rise=rise,
        tail=chest @ pa.move(0.0, -rise) @ pa.turn(p["tail"], TAIL_ROOT),
        leg_l=front("leg_l", SHOULDER_L), leg_r=front("leg_r", SHOULDER_R),
        foot_l=limb("foot_l", HEEL_L), foot_r=limb("foot_r", HEEL_R),
        hind_far=hind("hind_l", HIND_FAR_AT, HIND_SIZE_FAR, SOLE_L), hind_near=hind("hind_r", HIND_NEAR_AT, HIND_SIZE_NEAR, SOLE_R),
    )


def things(items, m):
    """The other things of a pose, ready to draw: each is (part, matrix, how solid), or a
    function that is given the pose's matrices (see rig()) and returns a list of those, for
    things that are held or that sit on Biscuit."""
    for item in items:
        for part, matrix, alpha in (item(m) if callable(item) else [item]):
            # (Nothing that has shrunk or faded to nothing: pa.Scene cannot draw a part of no size.)
            if alpha > 0.004 and abs(matrix[0, 0] * matrix[1, 1] - matrix[0, 1] * matrix[1, 0]) > 1e-6:
                yield part, matrix, min(alpha, 1.0)


def render(pose, density=DENSITY):
    """One frame: Biscuit in `pose`, as an RGBA array of the whole scene."""
    p = {**BASE, **pose}
    m = rig(p)
    scene = pa.Scene(VIEW, density, FEET, smooth=1 if density >= 1 else 2)
    for part, matrix, alpha in things(p["behind"], m):
        scene.draw(part, matrix, alpha)
    sitting = 1.0 - smooth(p["stand"], 0.0, 0.5)          # the paws it sits on go as it gets up, and its hind legs come
    standing = smooth(p["stand"], 0.5, 1.0)
    # (The ears bend over in their outer half; where they come out from behind the head they stay put.)
    scene.draw(flopped(ear_l, EAR_L_ROOT, -p["ear_l"], 100.0, 250.0), m["neck"])
    scene.draw(flopped(ear_r, EAR_R_ROOT, p["ear_r"], 100.0, 250.0), m["neck"])
    scene.draw(flopped(tail, TAIL_ROOT, p["curl"], 40.0, 270.0), m["tail"])
    if standing > 0:
        scene.draw(hind_far, m["hind_far"], standing)
    if sitting > 0:
        scene.draw(thigh, m["chest"], sitting)
        scene.draw(foot_l, m["foot_l"], sitting)
    scene.draw(risen(belly, m["rise"]), m["chest"])
    scene.draw(leg_l, m["leg_l"])
    scene.draw(leg_r, m["leg_r"])
    scene.draw(risen(torso_up if standing > 0 else torso, m["rise"]), m["chest"])
    if standing > 0:
        scene.draw(hind_near, m["hind_near"], standing)
    if sitting > 0:
        scene.draw(foot_r, m["foot_r"], sitting)
    scene.draw(head, m["neck"])
    eyes = p["eyes"] if isinstance(p["eyes"], tuple) else (p["eyes"], p["eyes"])
    for key, kind in zip(("l", "r"), eyes):
        if kind != "open":
            scene.draw(LIDS[(kind, key)], m["neck"])
    for key, part in (("l", brow_l), ("r", brow_r)):
        dx, dy, a = p["brow_" + key]
        scene.draw(part, m["neck"] @ pa.move(dx, dy) @ pa.turn(a, BROWS[key]))
    if p["mouth"] > 0.06:
        wide = 1.0 + 0.10 * (p["mouth"] - 1.0)
        scene.draw(mouth, m["neck"] @ pa.scale(wide, p["mouth"], about=MOUTH_HINGE))
    scene.draw(flopped(tuft, TUFT_ROOT, p["tuft"], 8.0, 90.0, cells=10), m["neck"])
    for part, matrix, alpha in things(p["before"], m):
        scene.draw(part, matrix, alpha)
    return scene.picture()


# ---------------------------------------------------------------- the things in its clips
# Painted from shapes with chibi_art's Canvas, in the picture's colours and with its dark line,
# each once, as a part with its middle at (0, 0); a clip puts one down with a matrix.
HEART, HEART_SHADE = (240, 96, 112), (190, 56, 80)
TREAT, TREAT_SHADE, TREAT_LIGHT = (214, 150, 84), (160, 96, 44), (246, 208, 150)
DUST, DUST_SHADE, DUST_LINE = (246, 236, 220), (214, 196, 178), (150, 122, 104)
GOLD = (255, 226, 130)


def prop(half_width, half_height, draw, name):
    """Something painted on a Canvas that reaches `half_width` and `half_height` units each way
    from its middle, as a part."""
    cv = art.Canvas(-half_width, -half_height, 2 * half_width, 2 * half_height, 1.0)
    draw(cv)
    return pa.Part(Image.fromarray(cv.picture(), "RGBA"), (-half_width, -half_height), (0.0, 0.0), name)


def _treat(cv):
    """A dog biscuit shaped like a bone, baked golden."""
    ends = [(-62, -22), (-62, 22), (62, -22), (62, 22)]
    shape = [art.oval(x, y, 27, 25) for x, y in ends] + [[(-64, -17), (64, -17), (64, 17), (-64, 17)]]
    m = cv.mask(shape[0])
    for pts in shape[1:]:
        m = m | cv.mask(pts)
    cv.paint(m.grown(cv.units(5.5)), LINE)
    cv.paint(m, TREAT)
    cv.shade(m, TREAT_SHADE, depth=13, soft=4, alpha=0.75)
    cv.rim(m, TREAT_LIGHT, depth=5.0, alpha=0.8, inset=3.0)
    cv.soft(m, art.oval(-30, -12, 40, 7, -4), (255, 244, 214), blur=2, alpha=0.9)
    for x, y in ((-26, 6), (0, -4), (26, 7), (-52, -16), (54, 16)):
        cv.within(m, art.oval(x, y, 4.2, 3.6), TREAT_SHADE, alpha=0.8)


def _heart(cv):
    pts = [(0, 54), (-36, 17), (-50, -7), (-41, -32), (-19, -38), (0, -21), (19, -38), (41, -32), (50, -7), (36, 17)]
    m = cv.mask(spline(pts, n=6))
    cv.paint(m.grown(cv.units(5.0)), LINE)
    cv.paint(m, HEART)
    cv.shade(m, HEART_SHADE, depth=10, soft=3)
    cv.soft(m, art.oval(-22, -16, 13, 7, -30), (255, 228, 232), blur=1.5, alpha=0.95)


def _exclaim(cv):
    bar = [(-12, -66), (16, -66), (7, 10), (-4, 10)]
    m = cv.mask(spline(bar, n=4)) | cv.mask(art.oval(0, 40, 13, 12))
    cv.paint(m.grown(cv.units(5.0)), LINE)
    cv.paint(m, GOLD)
    cv.rim(m, (255, 255, 240), depth=3.5)


def _streak(cv):
    """A streak of speed behind a dash."""
    cv.brush([(-150, 0), (150, 0)], DUST_LINE, 11.0, 22.0, taper=0.5, taper_end=0.0, alpha=0.7)
    cv.brush([(-136, 0), (144, 0)], DUST, 4.0, 13.0, taper=0.5, taper_end=0.0)


def _crumb(cv):
    m = cv.mask(art.oval(0, 0, 9, 8))
    cv.paint(m.grown(cv.units(3.5)), LINE)
    cv.paint(m, TREAT)
    cv.rim(m, TREAT_LIGHT, depth=2.5)


treat = prop(100, 58, _treat, "treat")
heart = prop(64, 66, _heart, "heart")
exclaim = prop(34, 80, _exclaim, "exclaim")
streak = prop(160, 22, _streak, "streak")
crumb = prop(16, 15, _crumb, "crumb")
star = prop(46, 46, lambda cv: art.sparkle(cv, 0, 0, 40, (255, 255, 255), DUST_LINE), "star")
gold_star = prop(46, 46, lambda cv: art.sparkle(cv, 0, 0, 40, (255, 240, 170), LINE), "gold_star")
puffs = [prop(100, 92, lambda cv, k=k: art.puff(cv, 0, 0, 70, DUST, DUST_LINE, seed=k, shade=DUST_SHADE), f"puff{k}") for k in range(3)]


def put(part, x, y, turn=0.0, size=1.0, alpha=1.0, wide=None):
    """A thing put down with its middle at (x, y), turned and sized: an entry for a pose's
    `behind` or `before`."""
    return (part, pa.move(x, y) @ pa.turn(turn) @ pa.scale(size if wide is None else wide, size), alpha)


def cloud(part, x, y, size, life, strength=1.0):
    """A puff of dust at a moment of its short life (0 to 1): it swells quickly and then thins
    away."""
    swell = smooth(life, 0.0, 0.25) * (1 - 0.4 * smooth(life, 0.3, 1.0))
    return put(part, x, y, 0.0, size * swell, strength * (1 - smooth(life, 0.45, 1.0)))


# ---------------------------------------------------------------- moving it about
FLOOR = float(FEET[1])


def hop(t, start, air, height, crouch=0.06, wind=0.16, land=0.2):
    """A hop that leaves the floor at `start` and lands `air` seconds later: (how far up, as a
    negative y; squash). It crouches first, stretches on the way up and squashes as it lands."""
    if start - wind <= t < start:
        return 0.0, crouch * math.sin(math.pi * 0.5 * (t - start + wind) / wind) ** 2 * (1.0 if t < start - 0.03 else 0.6)
    if start <= t < start + air:
        u = (t - start) / air
        return -height * 4 * u * (1 - u), -0.6 * crouch * math.sin(math.pi * u) ** 0.7 * (1 - 0.5 * u)
    if start + air <= t < start + air + land:
        v = (t - start - air) / land
        return 0.0, 1.15 * crouch * (1 - v) ** 2 * math.cos(math.pi * 0.5 * v)
    return 0.0, 0.0


def blink(t, at):
    """The eyes during a blink that starts at any of the times `at`: half shut, shut, half shut."""
    for b in at:
        if b <= t < b + 0.28:
            return "closed" if 0.09 <= t - b < 0.19 else "half"
    return None


def rate(values, fps, loops):
    """How fast each of a row of numbers is changing, per second."""
    n = len(values)
    out = []
    for i in range(n):
        a = values[(i - 1) % n] if (loops or i > 0) else values[i]
        b = values[(i + 1) % n] if (loops or i < n - 1) else values[i]
        out.append((b - a) * fps / 2)
    return out


def prepare(poses, fps, loops):
    """Follow-through, on springs: the ears flop out as Biscuit goes up and fly up as it comes
    down, and trail behind its head when that tips and behind the whole of it when it runs; the
    lick of hair does the same, quicker; the tail trails and curls; and the head sinks and bobs
    when it lands. A pose's own values for these are added to what the springs give."""
    full = [{**BASE, **p} for p in poses]
    side = [math.copysign(1.0, p["width"]) for p in full]
    vx = [v * s for v, s in zip(rate([p["x"] for p in full], fps, loops), side)]     # (as Biscuit feels it: turned round, the other way)
    vy = rate([p["y"] + 0.5 * p["nod"] for p in full], fps, loops)
    ay = rate(rate([p["y"] for p in full], fps, loops), fps, loops)
    tip = rate([p["head"] + p["lean"] for p in full], fps, loops)                    # degrees a second
    out = [dict(p) for p in poses]
    back = [clamp(0.016 * v, -14, 14) for v in vx]                                   # its nose is to the left: running, things trail to the right
    ears = {k: art.settle([clamp(-0.024 * v, -12, 26) + s * (0.07 * w + b) for v, w, b in zip(vy, tip, back)], fps, hz, 0.28, loops)
            for k, s, hz in (("ear_l", 1.0, 3.1), ("ear_r", -1.0, 3.5))}
    lick = art.settle([clamp(0.035 * v - 0.08 * w + 1.2 * b, -26, 26) for v, w, b in zip(vy, tip, back)], fps, 4.4, 0.26, loops)
    curl = art.settle([clamp(-0.030 * v - 1.3 * b, -26, 30) for v, b in zip(vy, back)], fps, 2.4, 0.3, loops)
    sink = art.settle([clamp(-v / 420.0, -30, 60) for v in ay], fps, 3.3, 0.42, loops)   # a weight on a spring, shaken by the body
    for i, (o, p) in enumerate(zip(out, full)):
        k = 1.0 - p["still"]     # 0 where the clip says nothing may stir (so that it comes round to the picture itself)
        o["ear_l"] = p["ear_l"] + k * ears["ear_l"][i]
        o["ear_r"] = p["ear_r"] + k * ears["ear_r"][i]
        o["tuft"] = p["tuft"] + k * lick[i]
        o["curl"] = p["curl"] + k * curl[i]
        o["nod"] = p["nod"] + k * clamp(sink[i], -8, 18)
    # The eyes never jump between open and shut: a frame with the lids half way comes between.
    shut = ("closed", "happy", "squint")
    eyes = [p["eyes"] if isinstance(p["eyes"], tuple) else (p["eyes"], p["eyes"]) for p in full]
    for i, o in enumerate(out):
        if i == 0 and not loops:
            continue
        o["eyes"] = tuple("half" if (was == "open" and now in shut) or (was in shut and now == "open") else now
                          for was, now in zip(eyes[i - 1], eyes[i]))
    return out


def wag(t, beats_a_second, size=1.0, lag=0.9):
    """The tail wagging: (turned at its root, curled at its tip), the tip a little behind."""
    w = 2 * math.pi * beats_a_second * t
    return 7.0 * size * math.sin(w), 13.0 * size * math.sin(w - lag)


def idle(t):
    """Sitting as in the picture: it breathes and pants, its tail wags, it blinks; it tips its
    head to one side with an ear cocked, taps its front paws for joy, and tips its head the
    other way. (The clip comes round to the picture itself.)"""
    breath = 0.5 - 0.5 * math.cos(2 * math.pi * t / 4.0)
    calm = smooth(t, 0.0, 0.5) * (1 - smooth(t, 7.5, 8.0))        # nothing moves at the very start and end
    tail, curl = wag(t, 1.0, 0.75 * calm)
    p = dict(breath=breath, tail=tail, curl=curl, mouth=1.0 + 0.045 * calm * math.sin(2 * math.pi * 2.5 * t),
             still=1.0 - smooth(t, 0.0, 0.4) * (1 - smooth(t, 7.6, 8.0)))
    aside = bump(t, 1.6, 0.35, 0.9, 0.4)                          # a look to one side, an ear cocked
    p["head"] = -7.0 * aside
    p["lean"] = -1.2 * aside
    p["ear_l"] = -9.0 * bump(t, 2.0, 0.1, 0.15, 0.2)
    lift = -7.0 * aside
    p["brow_l"], p["brow_r"] = (0.0, lift, -4.0 * aside), (0.0, lift, 3.0 * aside)
    joy = bump(t, 3.3, 0.2, 1.1, 0.3)                             # its front paws drum on the floor, its tail goes
    if joy > 0:
        beat = 2 * math.pi * 4.0 * (t - 3.3)
        p["leg_l"] = (0.0, 26.0 * joy * max(0.0, math.sin(beat)), 0.0)
        p["leg_r"] = (0.0, 26.0 * joy * max(0.0, -math.sin(beat)), 0.0)
        p["y"] = -7.0 * joy * abs(math.sin(beat))
        p["lean"] += 1.6 * joy * math.sin(beat)
        p["tail"], p["curl"] = (a + b for a, b in zip((p["tail"], p["curl"]), wag(t, 3.5, 1.3 * joy)))
        p["mouth"] = 1.0 + 0.16 * joy
    if 3.4 <= t < 4.5:
        p["eyes"] = "happy"
    curious = bump(t, 5.3, 0.35, 1.0, 0.45)                       # head on the other side, the other ear cocked
    p["head"] += 6.0 * curious
    p["lean"] += 1.0 * curious
    p["ear_r"] = -9.0 * bump(t, 5.75, 0.1, 0.15, 0.2)
    p["foot_r"] = (0.0, 0.0, -9.0 * bump(t, 6.3, 0.12, 0.1, 0.2) + 7.0 * bump(t, 6.6, 0.12, 0.1, 0.2))      # a wriggle of a hind paw
    e = blink(t, (1.1, 5.0, 7.0))
    if e:
        p["eyes"] = e
    return p


# The app moves a walking mate 0.55 of its height every second, and its height is that of the
# idle clip's frames: 969 units, so 534 units a second. A paw on the floor has to go back under
# the body exactly that fast, or it would seem to slip. (main() says so if this is out.)
WALK_SPEED = 534.0                        # units a second
WALK_PERIOD = 0.4                         # seconds for a step with each paw


def step(phase, reach, lift):
    """Where a paw is in a step, for a walk to the left: (across, how far off the floor). The
    first half on the floor, carried back as Biscuit goes forward; then lifted and brought on."""
    phase %= 1.0
    if phase < 0.5:
        return reach * (4 * phase - 1), 0.0
    v = (phase - 0.5) * 2
    return reach * (1 - 2 * smooth(v, 0, 1)), lift * math.sin(math.pi * v)


def trot(u, reach, lift=30.0):
    """The four legs at the moment `u` (0 to 1) of a trot: the pose's legs. Each front paw goes
    with the hind paw across from it, as far and as fast, so that none of the four slips."""
    (ax, al), (bx, bl) = step(u, reach, lift), step(u + 0.5, reach, lift)
    return dict(leg_l=(ax, al, 0.0), leg_r=(bx, bl, 0.0),
                hind_r=(ax, -al, 8.0 * al / lift), hind_l=(bx, -bl, 8.0 * bl / lift))


def walk(t):
    """A trot to the left (the app turns it round for the other way), up on all four legs: each
    paw is still on the floor while it carries Biscuit over it, and the tail is up and going."""
    u = t / WALK_PERIOD
    w = 2 * math.pi * u
    bob = abs(math.sin(w))
    p = dict(stand=1.0, y=-7.0 * bob, lean=-1.5, head=1.5 * math.sin(w), nod=4.0 * math.cos(2 * w - 0.8), ear_l=-3.0, ear_r=4.0,
             tail=-9.0 + 5.0 * math.sin(w), curl=-8.0 + 10.0 * math.sin(w - 0.9), mouth=1.04 + 0.04 * math.sin(2 * w))
    p.update(trot(u, WALK_SPEED * WALK_PERIOD / 4))
    return p


# Lying down, its chin not far above its front paws.
LYING = dict(down=1.0, nod=140.0, curl=26.0)


def lying(t):
    """Lying down: it pants and looks about, yawns hugely, smacks its lips, rests its chin on
    its paws for a moment with its tail thumping, and lifts its head again."""
    breath = 0.5 - 0.5 * math.cos(2 * math.pi * t / 3.0)
    tail, curl = wag(t, 1.0, 0.5)
    p = dict(LYING, breath=breath, tail=tail, curl=LYING["curl"] + curl, mouth=1.0 + 0.045 * math.sin(2 * math.pi * 2.5 * t))
    aside = bump(t, 0.5, 0.3, 0.8, 0.35)                          # a look to one side
    p["head"] = -6.0 * aside
    p["ear_l"] = -9.0 * bump(t, 0.9, 0.1, 0.15, 0.2)
    p["brow_l"], p["brow_r"] = (0.0, -6.0 * aside, -3.0 * aside), (0.0, -6.0 * aside, 3.0 * aside)
    yawn = bump(t, 2.1, 0.45, 0.65, 0.3)                          # a yawn: head back, ears back, mouth as wide as it goes
    if yawn > 0:
        p["mouth"] = lerp(p["mouth"], 1.5, yawn)
        p["head"] += -5.0 * yawn
        p["nod"] = LYING["nod"] - 26.0 * yawn
        p["ear_l"] += 13.0 * yawn
        p["ear_r"] = 13.0 * yawn
    if 2.3 <= t < 3.45:
        p["eyes"] = "closed"
    smack = bump(t, 3.5, 0.05, 0.45, 0.1)                         # and smacks its lips
    if smack > 0:
        p["mouth"] = 0.38 * max(0.0, math.sin(2 * math.pi * 3.0 * (t - 3.5))) * smack
    rest = bump(t, 4.05, 0.35, 0.75, 0.4)                         # its chin down on its paws, its tail thumping
    if t >= 4.0:
        p["nod"] = LYING["nod"] + 66.0 * rest
        p["head"] += 3.0 * rest
        p["mouth"] = lerp(0.0, 1.0, smooth(t, 5.35, 5.6)) * (1.0 + 0.045 * math.sin(2 * math.pi * 2.5 * t))
        thump = math.sin(2 * math.pi * 2.0 * t) * rest
        p["curl"] += 11.0 * thump
        if 4.3 <= t < 5.15:
            p["eyes"] = "half"
    e = blink(t, (0.3, 1.75, 5.7))
    if e:
        p["eyes"] = e
    return p


def asleep(t):
    """Asleep, its chin on its paws, its ears gone soft, breathing slowly; an ear twitches, and
    a paw, as it dreams. (The app adds the Zs.)"""
    breath = 0.5 - 0.5 * math.cos(2 * math.pi * t / 4.0)
    late = 0.5 - 0.5 * math.cos(2 * math.pi * (t - 0.5) / 4.0)
    twitch = bump(t, 2.6, 0.08, 0.06, 0.16)
    return dict(LYING, breath=breath, nod=204.0 + 5.0 * late, head=4.0 - 1.0 * late, eyes="closed", mouth=0.0,
                ear_l=24.0 - 3.0 * late, ear_r=21.0 - 3.0 * late - 12.0 * bump(t, 1.3, 0.08, 0.06, 0.16),
                curl=30.0 + 2.0 * late, tuft=6.0, leg_l=(-9.0 * twitch, 3.0 * twitch, 0.0), still=1.0)


def tippy_taps(t):
    """The clip shown during every built-in dance move: sat up, its front paws drumming on the
    floor, its tail going, a happy face."""
    w = 2 * math.pi * t
    tap = math.sin(4 * w)
    tail, curl = wag(t, 4.0, 1.2)
    return dict(y=-9.0 * abs(math.sin(2 * w)), lean=2.5 * math.sin(w), head=-3.0 * math.sin(w + 0.5), eyes="happy",
                mouth=1.12 + 0.08 * math.sin(2 * w), tail=tail, curl=curl,
                leg_l=(0.0, 30.0 * max(0.0, tap), 0.0), leg_r=(0.0, 30.0 * max(0.0, -tap), 0.0))


def carried(t):
    """Picked up: it hangs there, stretched, its paws paddling, its ears and its tail drooping,
    a worried face."""
    w = 2 * math.pi * t / 0.4
    s, quick = math.sin(w), math.sin(2 * w)
    return dict(squash=-0.035 + 0.008 * math.cos(2 * w), lean=3.0 * s, head=-2.0 * s, mouth=0.55 + 0.1 * quick,
                brow_l=(0.0, -7.0, -16.0), brow_r=(0.0, -7.0, 16.0), ear_l=30.0 + 5.0 * quick, ear_r=30.0 - 5.0 * quick,
                tail=6.0, curl=24.0 + 7.0 * quick, tuft=8.0,
                leg_l=(-12.0 - 26.0 * quick, -10.0 + 8.0 * quick, 0.0), leg_r=(12.0 - 26.0 * quick, -10.0 - 8.0 * quick, 0.0),
                foot_l=(0.0, 10.0, 9.0 * quick), foot_r=(0.0, 10.0, 9.0 * quick), still=1.0)


def falling(t):
    """Dropping through the air: ears and tail and the lick of hair streaming up, legs out,
    mouth wide open."""
    w = 2 * math.pi * t / 0.12
    s = math.sin(w)
    return dict(squash=-0.05, mouth=1.42, brow_l=(0.0, -15.0, -6.0), brow_r=(0.0, -15.0, 6.0),
                ear_l=-15.0 + 3.0 * s, ear_r=-15.0 - 3.0 * s, tuft=-24.0 + 5.0 * s, tail=-9.0, curl=-30.0 + 5.0 * s,
                leg_l=(-34.0 - 8.0 * s, 8.0, 0.0), leg_r=(34.0 - 8.0 * s, 8.0, 0.0),
                foot_l=(0.0, 4.0, 12.0 + 4.0 * s), foot_r=(0.0, 4.0, -12.0 + 4.0 * s), still=1.0)


# The mate's window. Nothing the app draws can go outside it: it reaches from the feet as far to
# each side as the idle clip is tall (about 965 units), and 1.8 times that upwards. A clip
# that goes somewhere (Zoomies, the biscuit thrown in for Biscuit Time) has to stay inside it,
# and main() says so if one does not.
REACH = 940.0                             # the furthest from the feet anything is drawn, to either side

# -- Zoomies
DASH = 320.0                              # how far it runs each way


def zoom_x(t):
    """Where Biscuit is during Zoomies: off to the left, all the way across to the right, and
    back to where it began."""
    if t < 0.5:
        return 0.0
    if t < 1.3:
        return -DASH * smooth(t, 0.5, 1.3)
    if t < 1.5:
        return -DASH
    if t < 2.5:
        return -DASH + 2 * DASH * smooth(t, 1.5, 2.5)
    if t < 2.7:
        return DASH
    return DASH * (1 - smooth(t, 2.7, 3.45))


def zoomies(t):
    """Zoomies, eight beats: a play bow, and off it tears to the left, turns on the spot (like
    a card), tears right across to the other side, turns again, and comes back to skid to a
    stop and sit, very pleased with itself."""
    x = zoom_x(t)
    speed = (zoom_x(t + 0.01) - zoom_x(t - 0.01)) / 0.02
    up = smooth(t, 0.28, 0.5) * (1 - smooth(t, 3.42, 3.64))       # up on its legs
    running = smooth(t, 0.45, 0.6) * (1 - smooth(t, 3.3, 3.5))
    w = 2 * math.pi * t / 0.2
    tail, curl = wag(t, 5.0, 1.1)
    p = dict(x=x, stand=up, mouth=1.16, tail=-8.0 * up + tail, curl=-10.0 * up + curl)
    if 0.08 <= t < 3.8:
        p["eyes"] = "happy"
    bow = bump(t, 0.05, 0.12, 0.1, 0.12)                          # a play bow: its front end down
    p["squash"], p["nod"] = 0.07 * bow, 26.0 * bow
    if running > 0:
        p.update(trot(t / 0.2, 62.0 * running, lift=34.0))
        p["y"] = -12.0 * running * abs(math.sin(w))
        p["lean"] = -6.0 * running                                # nose first
        p["head"] = 2.0 * math.sin(w)
    if 1.3 <= t < 1.5:                                            # round it goes, at each end
        p["width"] = math.cos(math.pi * ramp(t, 1.3, 1.5))
    elif 1.5 <= t < 2.5:
        p["width"] = -1.0
    elif 2.5 <= t < 2.7:
        p["width"] = -math.cos(math.pi * ramp(t, 2.5, 2.7))
    skid = bump(t, 3.36, 0.08, 0.05, 0.25)                        # and skids to a stop, leaning back
    p["squash"] += 0.06 * skid
    p["lean"] = p.get("lean", 0.0) + 5.0 * skid
    behind, before = [], []
    fast = clamp(abs(speed) / 600.0 - 0.45)                       # streaks of speed behind it
    if fast > 0:
        way = -1.0 if speed < 0 else 1.0                          # (it runs to the left: they are on its right)
        for k, (dx, dy, size) in enumerate(((370, -200, 1.5), (420, -420, 1.25), (360, -650, 1.4))):
            flutter = 30 * math.sin(9 * t + 2 * k)
            behind.append(put(streak, FEET[0] + x - way * (dx + flutter), FLOOR + dy, 0.0, size, min(1.0, 1.6 * fast), wide=way * size))
    for start, at, side, size in ((0.5, 0.0, 1, 1.0), (1.32, -DASH, -1, 1.1), (1.5, -DASH, -1, 0.8), (2.52, DASH, 1, 1.1),
                                  (2.7, DASH, 1, 0.8), (3.38, 0.0, -1, 1.2)):
        if start <= t < start + 0.45:                             # dust where it sets off, turns and stops
            life = ramp(t, start, start + 0.45)
            (behind if side * (x - at) < 0 else before).append(
                cloud(puffs[int(start * 10) % 3], FEET[0] + at + side * (170 + 90 * life), FLOOR - 70 - 50 * life, size, life))
    p["behind"], p["before"] = tuple(behind), tuple(before)
    return p


# -- Biscuit Time
CATCH = 1.26                              # when its jaws close on the biscuit
MOUTH_AT = (478.0, 548.0)                 # the middle of its open mouth


def treat_body(t):
    """What Biscuit does during Biscuit Time (the biscuit itself is put in by biscuit_time)."""
    quick = t >= 1.0
    tail, curl = wag(t, 5.0 if quick else 2.5, 1.2 if quick else 0.8)
    p = dict(tail=tail, curl=curl)
    watch = smooth(t, 0.3, 0.42) * (1 - smooth(t, 1.0, 1.12))     # it has seen it: ears up, brows up, mouth shut, nose up
    p["ear_l"] = p["ear_r"] = -11.0 * watch
    p["brow_l"], p["brow_r"] = (0.0, -12.0 * watch, -6.0 * watch), (0.0, -12.0 * watch, 6.0 * watch)
    p["head"] = 5.0 * watch
    y, squash = hop(t, 1.0, 0.5, 125.0, crouch=0.08, wind=0.22)   # up it goes
    p["y"], p["squash"] = y, squash
    air = clamp(-y / 100.0)
    p["leg_l"], p["leg_r"] = (-14.0 * air, 26.0 * air, 0.0), (14.0 * air, 26.0 * air, 0.0)
    p["foot_l"], p["foot_r"] = (0.0, 6.0 * air, 10.0 * air), (0.0, 6.0 * air, -10.0 * air)
    if t < 0.42:
        p["mouth"] = 1.0 - smooth(t, 0.3, 0.42)
    elif t < 0.98:
        p["mouth"] = 0.0
    elif t < CATCH:
        p["mouth"] = 1.45 * smooth(t, 0.98, 1.14)
    elif t < 1.7:
        p["mouth"] = lerp(1.45, 0.62, smooth(t, CATCH, CATCH + 0.06))          # snap
    elif t < 2.7:
        p["mouth"] = 0.5 + 0.34 * math.sin(2 * math.pi * 4.0 * (t - 1.7))      # munching
        p["nod"] = 5.0 * math.sin(2 * math.pi * 4.0 * (t - 1.7))
    elif t < 2.95:
        p["mouth"] = 0.0                                                       # gulp
        p["nod"] = 14.0 * bump(t, 2.7, 0.08, 0.04, 0.12)
    else:
        p["mouth"] = lerp(0.0, 1.22, smooth(t, 2.95, 3.1)) * (1 - 0.18 * smooth(t, 3.7, 4.0))   # and its tongue out, delighted
    if CATCH <= t < 3.78:
        p["eyes"] = "happy"
    joy = bump(t, 3.0, 0.15, 0.5, 0.25)                           # its front paws drum on the floor
    if joy > 0:
        beat = 2 * math.pi * 4.0 * (t - 3.0)
        p["leg_l"] = (0.0, 26.0 * joy * max(0.0, math.sin(beat)), 0.0)
        p["leg_r"] = (0.0, 26.0 * joy * max(0.0, -math.sin(beat)), 0.0)
        p["y"] = -7.0 * joy * abs(math.sin(beat))
    e = blink(t, (0.08,))
    if e:
        p["eyes"] = e
    return p


def biscuit_time(t):
    """Biscuit Time, eight beats: a biscuit is tossed in from the left; Biscuit spots it ("!"),
    watches it come, jumps and snaps it out of the air, munches it up with crumbs flying,
    gulps, and is delighted: hearts, its tongue out, its paws drumming."""
    p = treat_body(t)
    before = []
    if 0.34 <= t < 0.95:                                          # "!"
        a = bump(t, 0.34, 0.08, 0.3, 0.2)
        before.append(put(exclaim, FEET[0] + 330, FLOOR - 940 - 30 * a, 8.0, 0.6 + 0.5 * a, a))
    if 0.15 <= t < CATCH:                                         # the biscuit comes over in an arc, turning
        u = ramp(t, 0.15, CATCH)
        mx, my = pa.apply(rig(treat_body(CATCH))["neck"], MOUTH_AT)
        x = lerp(FEET[0] - 850.0, mx, u)                          # (from as far off as the window reaches)
        y = lerp(FLOOR - 760.0, my, u) - 400.0 * math.sin(math.pi * u) ** 0.9
        before.append(put(treat, x, y, 400.0 * (1 - u) + 4.0, 1.1, smooth(t, 0.15, 0.3)))
    elif CATCH <= t < 2.7:                                        # in its mouth, and smaller with every bite
        bites = min(4, int((t - 1.7) / 0.25) + 1) if t >= 1.7 else 0
        size = 1.1 * (1 - 0.19 * bites)
        before.append(lambda m, size=size: [put(treat, *pa.apply(m["neck"], (MOUTH_AT[0], MOUTH_AT[1] - 8)), 4.0, size)])
        for k in range(bites):                                    # crumbs
            born = 1.7 + 0.25 * k
            for j in range(3):
                life = (t - born) / 0.5
                if 0 <= life < 1:
                    way = -1 if (j + k) % 2 else 1
                    cx = FEET[0] - 22 + way * (60 + 150 * life) * (0.6 + 0.5 * rnd(k, j))
                    cy = FLOOR - 400 - 110 * life * (1 - life) * 4 * (0.4 + 0.6 * rnd(j, k)) + 260 * life * life
                    before.append(put(crumb, cx, cy, 300 * life, 1.0 - 0.4 * life, 1 - smooth(life, 0.7, 1.0)))
    for k, (dx, start) in enumerate(((-250, 2.95), (60, 3.15), (-90, 3.32))):
        a = bump(t, start, 0.12, 0.3, 0.25)                       # hearts
        if a > 0:
            rise = 170 * ramp(t, start, start + 0.7)
            before.append(put(heart, FEET[0] + dx, FLOOR - 1010 - rise - 40 * k, -12 + 12 * k, 0.7 + 0.15 * (k == 1), a))
    p["before"] = tuple(before)
    return p


# -- Good Dog!
def _bark(cv):
    """Three short strokes fanning out to the left: a bark."""
    for a in (-34, 0, 34):
        c, s_ = math.cos(math.radians(180 + a)), math.sin(math.radians(180 + a))
        line = [(22 * c, 22 * s_), (74 * c, 74 * s_)]
        cv.brush(line, LINE, 19.0, 15.0, taper=0.0, taper_end=0.0)
        cv.brush(line, GOLD, 9.0, 6.0, taper=0.0, taper_end=0.0)


bark = prop(96, 70, _bark, "bark")
BARKS = (4.85, 5.35)


JUMP = 6.3                                # when it leaves the floor in Good Dog!, and how long it is in the air
JUMP_AIR = 0.62


def good_dog_body(t):
    """What Biscuit does during Good Dog! (its tricks; the stars, barks and hearts are put in by
    good_dog)."""
    tail, curl = wag(t, 2.0, 0.8)
    p = dict(tail=tail, curl=curl, mouth=1.0 + 0.04 * math.sin(2 * math.pi * 2.5 * t))
    paw = bump(t, 0.3, 0.22, 1.0, 0.25)                           # "Paw!": a front paw held up and out, and it shakes
    p["leg_l"] = (0.0, 0.0, (100.0 + 9.0 * math.sin(2 * math.pi * 3.0 * t)) * paw)
    p["head"] = -6.0 * paw
    p["lean"] = -2.0 * paw
    up = bump(t, 1.9, 0.2, 0.8, 0.2)                              # "Spin!": up on its legs, a hop, and round
    p["stand"] = up
    if 2.15 <= t < 2.85:
        u = ramp(t, 2.15, 2.85)
        p["width"] = math.cos(2 * math.pi * smooth(u, 0.0, 1.0))
        p["y"] = -80.0 * math.sin(math.pi * u)
    p["squash"] = 0.06 * bump(t, 2.85, 0.03, 0.02, 0.2)
    lie = bump(t, 3.3, 0.25, 0.75, 0.25)                          # "Down!": flat on the floor, chin on its paws, looking up
    p["down"] = lie
    p["nod"] = 190.0 * lie
    if lie > 0:
        p["curl"] += 26.0 * lie + 9.0 * lie * math.sin(2 * math.pi * 3.0 * t)
        p["mouth"] = lerp(p["mouth"], 0.0, lie)
    p["brow_l"], p["brow_r"] = (0.0, -11.0 * lie, -9.0 * lie), (0.0, -11.0 * lie, 9.0 * lie)
    for start in BARKS:                                           # "Speak!": two barks
        b = bump(t, start, 0.05, 0.1, 0.14)
        if b > 0:
            p["mouth"] = lerp(0.25, 1.42, b)
            p["head"] += 6.0 * b
            p["nod"] += -12.0 * b
            p["y"] = -10.0 * b
            p["leg_l"], p["leg_r"] = (0.0, 12.0 * b, 0.0), (0.0, 12.0 * b, 0.0)
            p["ear_l"] = p["ear_r"] = -8.0 * b
    if BARKS[0] - 0.12 <= t < BARKS[1] + 0.3 and p["mouth"] < 0.26:
        p["mouth"] = 0.25                                         # (between the barks its mouth is nearly shut)
    if JUMP - 0.3 <= t < JUMP + JUMP_AIR + 0.3:                   # "Jump!": as high as it can, legs dangling, ears flying
        y, squash = hop(t, JUMP, JUMP_AIR, 230.0, crouch=0.10, wind=0.26, land=0.26)
        air = clamp(-y / 120.0)
        p["y"], p["squash"] = y, squash
        p["leg_l"], p["leg_r"] = (-16.0 * air, -12.0 * air, 0.0), (16.0 * air, -12.0 * air, 0.0)
        p["foot_l"], p["foot_r"] = (0.0, 8.0 * air, 12.0 * air), (0.0, 8.0 * air, -12.0 * air)
        p["mouth"] = lerp(p["mouth"], 1.3, air)
        p["tail"] += -8.0 * air
    praise = bump(t, 7.2, 0.12, 0.42, 0.22)                       # "Good dog!": its paws drum, its tail goes
    if praise > 0:
        beat = 2 * math.pi * 4.0 * (t - 7.2)
        p["leg_l"] = (0.0, 26.0 * praise * max(0.0, math.sin(beat)), 0.0)
        p["leg_r"] = (0.0, 26.0 * praise * max(0.0, -math.sin(beat)), 0.0)
        p["y"] = -7.0 * praise * abs(math.sin(beat))
        p["mouth"] = 1.0 + 0.2 * praise
        fast = wag(t, 5.0, 1.2 * praise)
        p["tail"], p["curl"] = p["tail"] + fast[0], p["curl"] + fast[1]
    if 7.22 <= t < 7.8 or 2.2 <= t < 2.95 or JUMP + 0.05 <= t < JUMP + JUMP_AIR + 0.2:
        p["eyes"] = "happy"
    e = blink(t, (0.1, 1.75, 4.6, 5.95))
    if e:
        p["eyes"] = e
    return p


def good_dog(t):
    """Good Dog!, sixteen beats: its tricks, one after another. It gives a paw and shakes; it
    gets up, hops and spins round; it lies down flat with its chin on its paws; it speaks,
    twice; it jumps as high as it can; and it is told how good it is."""
    p = good_dog_body(t)
    before, behind = [], []
    twinkles = [(0.72, 176, -262, 0.8, gold_star), (0.95, 128, -150, 0.55, star),      # by the paw it gives
                (JUMP + 0.2, 180, -900, 0.8, gold_star), (JUMP + 0.3, 840, -1040, 0.65, star), (JUMP + 0.38, 110, -560, 0.5, star)]
    for start, x, dy, size, part in twinkles:
        a = bump(t, start, 0.12, 0.2, 0.25)
        if a > 0:
            before.append(put(part, x, FLOOR + dy, 40 * a, size * (0.5 + 0.5 * a), a))
    for start in BARKS:
        a = bump(t, start + 0.02, 0.04, 0.14, 0.12)
        if a > 0:
            before.append(lambda m, a=a: [put(bark, *pa.apply(m["neck"], (158.0 - 30.0 * a, 468.0)), 6.0, 1.05 + 0.35 * a, a)])
    land = JUMP + JUMP_AIR
    if land <= t < land + 0.45:                                   # dust where it lands
        life = ramp(t, land, land + 0.45)
        for side in (-1, 1):
            behind.append(cloud(puffs[1 + (side > 0)], FEET[0] + 40 + side * (330 + 110 * life), FLOOR - 60 - 40 * life, 0.9, life))
    for k, (dx, start) in enumerate(((-250, 7.22), (70, 7.38))):
        a = bump(t, start, 0.12, 0.25, 0.22)
        if a > 0:
            rise = 150 * ramp(t, start, start + 0.6)
            before.append(put(heart, FEET[0] + dx, FLOOR - 1010 - rise - 40 * k, -12 + 22 * k, 0.75, a))
    p["before"], p["behind"] = tuple(before), tuple(behind)
    return p


CLIPS = {
    # key: name in the Dance move menu, the clip, its length, frames a second, pixels (1: full)
    "idle": (None, idle, 8.0, 10, 1.0),
    "walk": (None, walk, WALK_PERIOD, 25, 1.0),
    "sit": (None, lying, 6.0, 12, 1.0),
    "sleep": (None, asleep, 4.0, 10, 1.0),
    "dance": ("Tippy Taps", tippy_taps, 1.0, 20, 1.0),
    "dance_zoomies": ("Zoomies", zoomies, 4.0, 20, 0.75),
    "dance_biscuit_time": ("Biscuit Time", biscuit_time, 4.0, 20, 0.75),
    "dance_good_dog": ("Good Dog!", good_dog, 8.0, 15, 0.7),
    "drag": (None, carried, 0.4, 20, 1.0),
    "fall": (None, falling, 0.24, 25, 1.0),
}

SHOWCASE = [
    # The picture in the README (docs/biscuit.png): name, clip, the moment shown (s), and the
    # colour of the ring under a dance.
    ("Idle", "idle", 0.0, None),
    ("Walking", "walk", 0.12, None),
    ("Tippy Taps (every move)", "dance", 0.3, (240, 170, 90)),
    ("Zoomies", "dance_zoomies", 2.0, (120, 190, 230)),
    ("Biscuit Time", "dance_biscuit_time", 1.2, (240, 150, 90)),
    ("Good Dog!", "dance_good_dog", 0.95, (250, 200, 110)),
    ("Lying down", "sit", 2.6, None),
    ("Napping", "sleep", 2.0, None),
]

TARGET_HEIGHT = 136                       # how tall Biscuit sitting still is on screen, in pixels at 100%
# The clips are saved as WebP with their colours a little lossy (95 of 100) and how see-through
# each pixel is exact: lossless, a painted picture like this one makes the pack about 25 MB on
# disk instead of 9, for a difference that cannot be seen at the size it is shown.
QUALITY = 95


PARTS = dict(head=head, mouth=mouth, brow_l=brow_l, brow_r=brow_r, tuft=tuft, ear_l=ear_l, ear_r=ear_r, tail=tail, torso=torso,
             torso_up=torso_up, thigh=thigh, belly=belly, leg_l=leg_l, leg_r=leg_r, foot_l=foot_l, foot_r=foot_r, hind_near=hind_near,
             hind_far=hind_far, treat=treat, bark=bark, **{f"eyes_{kind}_{key}": part for (kind, key), part in LIDS.items()})


def look(folder):
    """Saves every cut-out part on a chequered ground, and Biscuit sitting as the frames have
    it, on white, green and black: for looking at when the cutting is changed."""
    folder.mkdir(parents=True, exist_ok=True)
    for name, part in PARTS.items():
        w, h = part.image.size
        yy, xx = np.mgrid[0:h, 0:w]
        squares = ((xx // 12 + yy // 12) % 2 * 60 + 150).astype(np.uint8)
        ground = Image.fromarray(np.dstack([squares] * 3 + [np.full_like(squares, 255)]), "RGBA")
        ground.alpha_composite(part.image)
        ground.convert("RGB").save(folder / f"part_{name}.png")
    frames = [Image.fromarray(render(pose, DENSITY), "RGBA") for pose in ({}, dict(stand=1.0), dict(LYING))]
    boxes = [frame.getbbox() for frame in frames]
    box = (min(b[0] for b in boxes), min(b[1] for b in boxes), max(b[2] for b in boxes), max(b[3] for b in boxes))
    w, h = box[2] - box[0] + 20, box[3] - box[1] + 20
    page = Image.new("RGB", (3 * w, 3 * h))
    for row, frame in enumerate(frames):
        for k, colour in enumerate(((255, 255, 255), (0, 230, 60), (16, 16, 18))):
            ground = Image.new("RGBA", (w, h), colour + (255,))
            ground.alpha_composite(frame.crop(box), (10, 10))
            page.paste(ground.convert("RGB"), (k * w, row * h))
    page.save(folder / "standing.png")
    print(f"{folder}: {len(PARTS)} parts and standing.png (sitting, up on its legs and lying down, on white, green and black)")


def check():
    """Is Biscuit sitting still the picture? Draws the pose with nothing changed at the
    picture's own size, compares it with the picture inside the figure, and says whether the
    idle clip starts in that very pose."""
    frame = render({}, 1.0)
    x0, y0 = int(-VIEW[0] - FEET[0]), int(-VIEW[1] - FEET[1])     # where the picture's corner is in the frame
    outside = frame.copy()
    outside[y0:y0 + H, x0:x0 + W] = 0
    full = frame[y0:y0 + H, x0:x0 + W]
    alpha = full[..., 3].astype(np.float32) / 255.0
    shown = full[..., :3].astype(np.float32) * alpha[..., None] + PAPER_COLOUR * (1.0 - alpha[..., None])
    colour = np.abs(shown - RGB).max(axis=2)[SOLID]
    print(f"the figure: {int(SOLID.sum())} solid pixels of the picture's {W * H}")
    print(f"colour inside it: differs by at most {int(colour.max())} of 255, on average {colour.mean():.3f} "
          f"({int((colour > 1).sum())} pixels by more than 1, {int((colour > 16).sum())} by more than 16)")
    print(f"its edge (how see-through): differs by at most {float(np.abs(alpha - ALPHA).max()):.3f} of 1 from the figure's own")
    print(f"drawn outside the picture's frame: {int((outside[..., 3] > 0).sum())} pixels")
    _, clip, seconds, fps, _ = CLIPS["idle"]
    poses = prepare([clip(i / fps) for i in range(int(round(seconds * fps)))], fps, True)
    print("the idle clip starts in this pose exactly:", "yes" if np.array_equal(render(poses[0], 1.0), frame) else "no")


def main():
    args = sys.argv[1:]
    if "--showcase" in args:
        art.showcase(PACK.parent.parent / "docs" / "biscuit.png", SHOWCASE, CLIPS, render, VIEW, {}, prepare=prepare)
        return
    if "--check" in args:
        check()
        return
    if "--parts" in args:
        look(Path(args[args.index("--parts") + 1]))
        return
    only = [a for a in args if not a.startswith("--")]
    manifest = art.build_pack(PACK, "Biscuit", CLIPS, render, VIEW, DENSITY, {}, TARGET_HEIGHT, prepare=prepare, only=only,
                              sheet=HERE / "sheet.png" if "--sheet" in args else None, quality=QUALITY, facing="left")
    # How fast the app will move it when it walks (see WALK_SPEED).
    sitting = int(render({}, DENSITY)[..., 3].any(axis=1).sum()) / DENSITY
    speed = 0.55 * manifest["height"] * sitting / TARGET_HEIGHT
    if abs(speed - WALK_SPEED) > 0.02 * WALK_SPEED:
        print(f"note: the app will walk Biscuit at about {speed:.0f} units a second, and WALK_SPEED is {WALK_SPEED:.0f}: "
              "set it to that and build the walk again, or its paws will seem to slip")
    # Does every clip fit in the mate's window? (See REACH.) Measured in the idle clip's pixels.
    tall = Image.open(PACK / manifest["clips"]["idle"]["file"]).height - 4
    for key, entry in manifest["clips"].items():
        size, scale = Image.open(PACK / entry["file"]).size, entry.get("scale", 1.0)
        left, up = entry["anchor"][0] * scale, entry["anchor"][1] * scale
        right = size[0] * scale - left
        if max(left, right) > tall or up > 1.8 * tall:
            print(f"note: {key} reaches {left:.0f} px to the left of the feet, {right:.0f} to the right and {up:.0f} above them; "
                  f"the mate's window reaches {tall} to each side and {1.8 * tall:.0f} above, so some of it will be cut off")


if __name__ == "__main__":
    main()
