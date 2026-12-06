#!/usr/bin/env python3
"""Draws Munchlax and builds every animation in the pack.

    python3 make_frames.py                # writes the clips and character.json into the pack
    python3 make_frames.py --sheet        # also saves sheet.png, frames of every clip on one page
    python3 make_frames.py walk drag      # rebuilds only the clips named
    python3 make_frames.py --turn         # saves turn.png: the model standing, seen from eight sides
    python3 make_frames.py --showcase     # draws docs/munchlax.png, its picture in the README

No picture is read here. Munchlax is a model in three dimensions, described by this script
as a handful of solids, and drawn afresh for every frame: for each pixel, a straight line is
followed from the eye into the scene until it meets the model, and the pixel is painted by
what it met there and how the light falls on it. The numbers that give the model its shape
were fitted to four pictures of it, from the front, the back, the side and three-quarters
on, until the model drawn from each of those four places lay on top of its picture.

Most of its parts are given by their cross-sections: at each point along a part's axis, how
wide it is and how deep in front and behind. Its head, its body, its ears and its arms are
all made that way, which is what lets the head be flat underneath, the body swell at the
belly and flare at the hem, the ears be fat and blunt, and the arms be soft flippers.

Because it is a real solid seen from a real place, it can turn right round, look about, nod,
open its mouth and sit down, and what is painted on it turns with it; and it is seen as an
eye close to it would see it, the near side of it a little larger than the far side.

Each clip is a small function of time that returns a pose. Its ears, its arms and the hem
of its fur are not posed by hand beyond that: springs carry them, pushed about by how the
rest of it moves, so they lag behind a hop and swing when it lands. Each pose is then stood
on the floor of the picture, so that nothing sinks below it or floats above it.

Needs numpy and pillow. This folder starts with "_", so the app does not load anything
from it.
"""
import json
import math
import multiprocessing
import os
import random
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
PACK = HERE.parent
F = np.float32

# ---------------------------------------------------------------- sizes
# Positions are in units. x is to our right, y is up from the floor and z is towards us;
# x = 0, z = 0 is between its feet. Standing, Munchlax is about 275 units tall to the tips
# of its ears, and the top of its head is at about 215.

# Both of these can be set from outside for a quick look at a change, which is rougher but
# several times faster: MUNCHLAX_SS=1 python3 make_frames.py walk. Build without it to keep.
OUT = float(os.environ.get("MUNCHLAX_OUT", 1.0))           # saved pixels per unit
SS = int(os.environ.get("MUNCHLAX_SS", 3))                 # drawn this many times larger and averaged down, for smooth edges
X0, Y0, X1, Y1 = -300, -60, 300, 470     # the sheet it is drawn on, in units across and up from the anchor
W, H = round((X1 - X0) * OUT), round((Y1 - Y0) * OUT)

# The eye: close to it and above its eyes, as in the pictures it was fitted to, so the
# near side of it is seen a little larger than the far side, and from above.
CAM_UP, CAM_FAR, CAM_DOWN = 190.0, 400.0, 8.0   # how high the eye is, how far from its middle, and how far it looks down (degrees)

# The head: round as seen from above, wider than it is tall and flatter underneath, cut in
# two all the way round along the line of its mouth. What is above the cut is teal and
# what is below it, the jaw, is cream.
HEAD = (0.0, 159.0, -0.2)                 # its middle: the height at which it is widest
HEAD_RX, HEAD_FRONT, HEAD_BACK = 69.0, 62.7, 67.3          # half as wide, and how deep in front of its middle and behind
HEAD_UP, HEAD_DOWN = 55.9, 47.9          # how far it goes above its middle, and below
HEAD_N_UP, HEAD_N_DOWN = 2.08, 2.63        # how square its outline is above the middle and below: 2 is an oval, more is squarer
HEAD_SQUARE = 2.0                        # and how square it is seen from above
NECK = (0.0, 118.0, 0.0)                 # the head turns, nods and tips about this
# The cut, in the head's own measurements (from its middle): how high it is in the middle,
# how much higher at the front than at the back, and how much it rises to each side.
MOUTH_Y, MOUTH_SLOPE, MOUTH_SMILE = -13.8, 0.023, -0.1
# The mouth opens about a line across the middle of the head, from side to side, so its
# corners are at the sides of the head and behind them the head stays whole.
GAPE = 40.0                              # degrees between the two halves with its mouth wide open
JAW_SHARE = 0.66                         # how much of that is the jaw dropping; the rest is the top of the head tipping back
TOOTH = (16.1, 3.4, 6.0)                 # the two teeth on its jaw: how far out from the middle, half as wide at the root, how tall
TOOTH_FLAT = 2.6                         # how many times thinner a tooth is from front to back than it is wide: it lies flat on the lip
EYE = (20.1, 15.2)                       # an eye: how far out from the middle, and above it
EYE_A, EYE_B = 8.55, 13.8                # half as wide, half as tall
EYE_LEAN = -9.0                           # degrees the top of each eye leans outwards
EYE_RIM = 0.9                            # the dark line round it
LID_LINE = 1.5                           # and the one along the edge of a lid, which is all there is of a shut eye
LID_DROOP = 0.14                         # how much lower a half-shut lid is at the outer end of the eye, for each unit across
PUPIL = (1.25, 1.95)                       # half as wide, half as tall
PUPIL_AT = (2.9, -0.6)                   # where it sits in the eye: towards the nose, and up
CREASE = 0.45                            # half as thick as the dark crease along the line of its mouth
SPOT = (0.0, 4.0, 11.0, 26.0)             # the cream spot on top of its head, in front of the ears: across, forward, and its size

# An ear: a blunt bullet standing on the head. Where its root is on the head, how long it
# is, half as wide and half as deep at the root, how blunt it is (its width goes as how far
# it is below the tip, to this power: 1 is a plain cone, and less is blunter), and how far
# it leans outwards and backwards, in degrees.
EAR_ROOT = (25.0, 35.8, -2.4)
EAR_LONG, EAR_WIDE, EAR_DEEP = 81.3, 29.6, 26.0
EAR_BLUNT = 0.58
EAR_LEAN = (1.8, 3.6)
EAR_SINK = 14.0                          # how far the root is carried on down into the head

# The body: at each of these heights it is so wide, so deep in front and so deep behind;
# the first of each is at the notches of the hem, wherever they come. Its top is hidden by
# the head. Its lower edge is a hem cut into points, which splay outwards.
BODY_AT = (40.0, 60.0, 82.0, 106.0, 130.0, 152.0)
BODY_WIDE = (76.4, 77.6, 79.8, 73.3, 60.0, 36.6, 16.0)
BODY_FRONT = (76.0, 76.2, 70.8, 64.7, 49.6, 32.4, 16.0)
BODY_BACK = (74.2, 68.1, 62.5, 55.2, 45.5, 32.7, 16.0)
HEM_POINTS, HEM_LOW = 23, 15.4           # the hem: how many points, and how high above the floor their tips are
HEM_LONG, HEM_SPLAY = 16.0, 52.0         # how long a point is, and how far from straight down it points, in degrees
# The points are not all one length: each is this share of HEM_LONG, going round from the front.
HEM_VARY = (1.2, 0.89, 1.05, 0.98, 0.91, 0.95, 0.95, 1.0, 1.05, 1.12, 1.03, 1.13,
            1.06, 1.02, 0.98, 0.9, 0.83, 1.0, 0.99, 1.04, 1.04, 0.87, 0.93)
HEM_THICK = 2.5                          # the hem is a skirt this thick, hollow underneath
HEM_EASE = 8.0                           # the splay comes on gradually, from this far above the notches, so no ridge shows there
HIP = (0.0, 36.0, 0.0)                   # what is above its feet leans and bows about this
PATCH = (0.0, 98.4, 31.3, 28.0)          # the cream patch on its belly: across, up, half as wide, half as tall
SOFT = 3.3                               # how soft the edge of the patch is, in units

# The arms: soft flippers, oval across, each ending in a paw with four short pointed
# fingers and a thumb. Along each, from the shoulder to the end of the paw, it is so thick
# (from its inside to its outside) and so wide (from front to back).
SHOULDER = (51.0, 101.7, 7.0)
ARM_OUT, ARM_FORWARD = 36.4, 15.0        # degrees out from straight down that an arm hangs, and forwards
ARM_ROLL, ARM_BENT = 18.0, 6.0            # how far its outer side is turned to the front, and how far it is bent at the elbow, as it hangs
ARM_LONG = 64.8
ARM_AT = (0.0, 0.3, 0.65, 0.9, 1.0)      # how far along, as a share of its length
ARM_CAP = 12.0                           # how far the shoulder is rounded over above where the arm turns
ARM_END = (6.0, 2.0)                     # how far from its end the paw is rounded over: in its thickness, and in its width
ARM_THICK = (8.5, 14.2, 13.4, 9.9, 6.0)  # half as thick
ARM_WIDE = (18.8, 25.6, 23.7, 22.0, 20.5)  # half as wide
ARM_JOIN = 9.0                           # how far an arm runs into the body at the shoulder; lower down there is a crease between them
PAW_SLANT = 0.12                         # the end of the paw slants: its front edge is this much shorter than its middle, for each unit forward
# Its fingers are flat points side by side on the end of the paw: how many, how far apart,
# how long, and how wide at the tip. Its thumb is one more such point, on the front edge of
# the paw: how far along the arm, how long, and how wide at the root and at the tip.
FINGERS = (4, 10.4, 6.5, 0.5)
THUMB = (0.72, 8.0, 4.6, 0.5)
DIGIT_FLAT = 1.8                         # how many times thinner a finger is through the paw than it is wide
ELBOW = 0.45                             # the share of the way along at which an arm bends

# The feet: each the top half of an egg, flat on the floor, with three claws that point
# down at the floor in front of it. Most of them is under the hem.
FOOT = (40.0, 0.0, -6.0)                 # where the middle of a foot's sole is: out from the middle, above the floor, in front
FOOT_R = (18.0, 18.0, 34.0)              # half as wide, how tall, half as long
FOOT_OUT = 14.0                          # degrees its toes are turned outwards
# The claws, cones: how far apart they are, how thick at the root and at the tip, how far
# forward along the foot each of those is, and how high the root is.
CLAW = (11.0, 6.0, 2.2, 24.0, 38.0, 10.0)

# ---------------------------------------------------------------- colours
# Each colour is two or three, 0..1: what it is where the light falls full on it, what it
# goes where it turns away, and, for some, what it is half way between (without one, it
# goes straight from the one to the other). They were measured on the pictures it was
# fitted to, as was how the light falls: see `shade` below.

def rgb(r, g, b):
    return np.array([r, g, b], np.float32) / 255


TEAL = (rgb(87, 141, 139), rgb(45, 80, 110))         # its fur: its shade is bluer as well as darker
INSIDE = (rgb(70, 116, 124), rgb(46, 78, 106))       # the underside of the hem
CREAM = (rgb(248, 224, 168), rgb(153, 126, 117), rgb(212, 178, 133))     # its belly, the spot on its head and its feet
JAW = (rgb(238, 207, 152), rgb(150, 125, 116), rgb(200, 166, 128))       # its jaw, which is duskier, in the shade of its head
WHITE = (rgb(250, 236, 214), rgb(190, 180, 184))     # its teeth
CLAW_WHITE = (rgb(240, 224, 208), rgb(186, 172, 164))  # its claws, which are a warmer white
EYE_WHITE = (rgb(250, 236, 214), rgb(226, 214, 204))  # the whites of its eyes, which hardly darken whichever way they face
LINE = rgb(68, 82, 86)                               # the line round an eye, and the line a shut eye makes
PUPIL_INK = rgb(70, 52, 46)                          # its pupils
SEAM = rgb(48, 62, 64)                               # the line of its mouth
MOUTH = (rgb(150, 44, 62), rgb(86, 22, 44))
TONGUE = (rgb(244, 132, 150), rgb(196, 90, 120))
RED = (rgb(232, 52, 46), rgb(150, 20, 40))           # an apple
STALK = (rgb(120, 82, 46), rgb(80, 50, 30))
LEAF = (rgb(110, 190, 70), rgb(50, 124, 60))
BOWL = (rgb(232, 96, 74), rgb(142, 44, 62))          # a bowl, its rim, and what it is heaped with
BOWL_RIM = (rgb(252, 238, 212), rgb(186, 170, 172))
HEAP = (rgb(226, 132, 160), rgb(142, 70, 108))
AGUAV = (rgb(124, 198, 98), rgb(50, 118, 86))        # an Aguav Berry: green, with a pale base
AGUAV_BASE = (rgb(240, 228, 152), rgb(170, 150, 110))
CHESTO = (rgb(88, 108, 218), rgb(44, 50, 128))       # a Chesto Berry: blue, with a tan cap
CHESTO_CAP = (rgb(228, 198, 142), rgb(150, 118, 100))
BLOCKS = {"block_pink": (rgb(248, 152, 182), rgb(170, 82, 122)),       # Poké Blocks
          "block_blue": (rgb(122, 184, 242), rgb(58, 100, 172)),
          "block_gold": (rgb(250, 210, 92), rgb(182, 130, 50))}
WHIFF = rgb(255, 238, 206)                           # a smell on the air
SPARK = rgb(255, 214, 60)
SPARK_LIGHT = rgb(255, 246, 180)
BUBBLE = rgb(190, 232, 255)
DUST = rgb(236, 232, 224)

# The light stays where it is as Munchlax turns: it is fixed to the picture, not to it.
# These are directions as we see them: to our right, up, and towards us.
LIGHT = (0.39, 0.66, 0.64)               # the way to the light
# A surface begins to be lit when it faces the light by the first of these, and is lit by
# the second; after that it goes on getting lighter, from this share of full.
TURN = (-0.25, 0.29, 0.42)
SHUT_IN = (0.15, 0.60)                   # how open to the light a place must be to be lit at all, and to be fully lit
CREASE_TINT = (0.86, 0.90, 0.98)         # what is left of the light in a tight crease, which goes bluer as well as darker
CREASE_FROM = 0.35                       # and how shut in a place must be before that begins
SHADOW = 0.40                            # how much of the light a shadow thrown by another part takes away
# The warm light on its edges: how far a surface must be turned from us for it to begin and
# to be full, the same for how far it must face up and to the right, and how strong it is.
RIM = (0.50, 0.66, 0.25, 0.80, 0.95)
RIM_WAY = (0.743, 0.669)                 # the way those edges face, as we see them: up and to the right
# It is for edges that face upwards, from the first of these to the second (how far up a
# surface faces, of 1); one that faces sideways has this share of it, this much nearer its edge.
RIM_TOP = (0.10, 0.65, 0.62, 0.14)
RIM_LIGHT = rgb(232, 166, 67)            # the warm light itself, laid over what is there as a screen
RIM_LEFT = (0.58, 0.72, 0.86, 0.97, (-0.731, 0.682))      # a second, dim one on its upper left edges, above its hem
RIM_LEFT_LIGHT = rgb(108, 36, 26)
OUTLINE = (0.13, 0.80)                   # its very edge is darker: where it is turned this far from us, by this much


# ---------------------------------------------------------------- turning things

def rx(deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]])


def ry(deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])


def rz(deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]])


class Frame:
    """Where a part is: a point p of the part is at M p + t in the room."""

    def __init__(self, M=None, t=(0, 0, 0)):
        self.M = np.eye(3) if M is None else np.asarray(M, float)
        self.t = np.asarray(t, float)

    def then(self, M=None, t=(0, 0, 0), about=None):
        """This frame with a part moved inside it: turned (or stretched) by M about a point
        of this frame, then moved by t."""
        M = np.eye(3) if M is None else np.asarray(M, float)
        t = np.asarray(t, float)
        if about is not None:
            about = np.asarray(about, float)
            t = t + about - M @ about
        return Frame(self.M @ M, self.M @ t + self.t)

    def at(self, p):
        return self.M @ np.asarray(p, float) + self.t

    def way(self, v):
        return self.M @ np.asarray(v, float)

    def ready(self):
        """Made ready to be asked about a great many points at once."""
        inv = np.linalg.inv(self.M)
        self.inv = [[F(v) for v in row] for row in inv]
        self.t32 = [F(v) for v in self.t]
        # A step of 1 in the room is at least this long in the part, so a distance
        # measured in the part is at least this share of it in the room.
        self.shrink = F(1.0 / max(np.linalg.svd(inv, compute_uv=False).max(), 1e-6))
        return self

    def local(self, x, y, z):
        i, t = self.inv, self.t32
        dx, dy, dz = x - t[0], y - t[1], z - t[2]
        return (i[0][0] * dx + i[0][1] * dy + i[0][2] * dz,
                i[1][0] * dx + i[1][1] * dy + i[1][2] * dz,
                i[2][0] * dx + i[2][1] * dy + i[2][2] * dz)


# ---------------------------------------------------------------- solids
# Each of these says how far a point is from the surface of a solid: less than nothing
# inside it. They need not be exact, but they must be nearly so close to the surface, and
# must never say much further than it is.

class Lathe:
    """A solid given by its cross-sections along an axis: at each place along it, an oval
    so wide (half its width, across x) and so deep in front of the axis (z > 0) and behind
    it. The three are given as functions of the place along the axis.

    How far a point is from it is looked up, not worked out: the solid is first made
    round, by measuring forwards and backwards in "depths" instead of units, and how far
    every point of a fine grid is from the outline of that round solid is worked out once
    and kept. That is exact for a round solid, and close for an oval one."""

    CELL = 0.5                           # how fine the grid is, in units
    EASE = 10.0                          # its front and its back run into each other over this far each side of its middle
    ROOM = 18.0                          # how far beyond the solid the grid goes: further than anything asks about its surroundings

    def __init__(self, start, end, wide, front, back=None, square=2.0):
        cell = self.CELL
        self.square = square                                # how square it is seen from its end: 2 is an oval, more is squarer
        t = np.linspace(start, end, max(8, int(round((end - start) / (2 * cell))) + 1))
        w = np.maximum(np.asarray(wide(t), float), 0.0)
        # How deep it is for its width, in front and behind, at each place along it.
        self.at0, self.per, self.count = F(start), F((len(t) - 1) / (end - start)), len(t)
        fat = np.nonzero(w >= 0.2 * w.max())[0]              # where it is too thin to say, it is as its nearest fat part

        def share(depth):
            ratio = np.asarray(depth(t), float) / np.maximum(w, 1e-9)
            ratio = ratio[np.clip(np.arange(len(t)), fat[0], fat[-1])]
            return np.clip(ratio, 0.25, 4.0).astype(np.float32)
        self.front = share(front)
        self.back = self.front if back is None else share(back)
        # The outline, closed along the axis, and the grid of how far each point is from it.
        ox, oy = np.concatenate([[0.0], w, [0.0]]), np.concatenate([[t[0]], t, [t[-1]]])
        rr = np.arange(0.0, w.max() + self.ROOM + cell, cell)
        tt = np.arange(start - self.ROOM, end + self.ROOM + cell, cell)
        R, T = np.meshgrid(rr, tt)
        best = np.full(R.shape, np.inf)
        ax, ay, bx, by = ox[:-1], oy[:-1], ox[1:], oy[1:]
        for i in range(0, len(ax), 24):
            ex, ey = (bx - ax)[i:i + 24], (by - ay)[i:i + 24]
            px, py = R[..., None] - ax[i:i + 24], T[..., None] - ay[i:i + 24]
            along = np.clip((px * ex + py * ey) / np.maximum(ex * ex + ey * ey, 1e-12), 0.0, 1.0)
            best = np.minimum(best, np.hypot(px - along * ex, py - along * ey).min(axis=-1))
        inside = (T >= t[0]) & (T <= t[-1]) & (R < np.interp(T, t, w))
        grid = np.where(inside, -best, best).astype(np.float32)
        self.grid, self.wide_, self.high = grid.ravel(), len(rr), len(tt)
        self.low, self.per_cell = F(tt[0]), F(1 / cell)
        self.r_max, self.t_max = F(rr[-1]), F(tt[-1])

    def deep(self, t, z):
        """How deep it is for its width at each point's place along the axis."""
        u = np.clip((t - self.at0) * self.per, 0.0, F(self.count - 1.001))
        i = u.astype(np.int32)
        part = u - i
        front = self.front[i] + (self.front[i + 1] - self.front[i]) * part
        if self.back is self.front:
            return front
        back = self.back[i] + (self.back[i + 1] - self.back[i]) * part
        return back + (front - back) * glide(z * F(0.5 / self.EASE) + F(0.5))

    def far(self, x, t, z, deep=None):
        c = self.deep(t, z) if deep is None else deep
        zs = z / c
        if self.square == 2.0:
            r = np.sqrt(x * x + zs * zs)
        else:
            n = F(self.square)
            r = (np.abs(x) ** n + np.abs(zs) ** n) ** (1 / n)
        u, v = r * self.per_cell, (t - self.low) * self.per_cell
        iu = np.clip(u.astype(np.int32), 0, self.wide_ - 2)
        iv = np.clip(v.astype(np.int32), 0, self.high - 2)
        fu, fv = np.clip(u - iu, 0.0, 1.0), np.clip(v - iv, 0.0, 1.0)
        i = iv * self.wide_ + iu
        g = self.grid
        d = (g[i] * (1 - fu) + g[i + 1] * fu) * (1 - fv) + (g[i + self.wide_] * (1 - fu) + g[i + self.wide_ + 1] * fu) * fv
        # Off the grid: what was looked up is for the nearest point of the grid's edge, and
        # the solid is at least that far from there and the point is further off still,
        # at right angles or more to it.
        out_r, out_t = np.maximum(r - self.r_max, 0.0), np.maximum(np.maximum(self.low - t, t - self.t_max), 0.0)
        d = np.where((out_r > 0) | (out_t > 0), np.sqrt(d * d + out_r * out_r + out_t * out_t), d)
        return d * np.minimum(c, F(1.0))


def spline(at, values):
    """A smooth curve through some values at some places, as a function."""
    at, values = np.asarray(at, float), np.asarray(values, float)
    n = len(at)
    h = np.diff(at)
    A = np.zeros((n, n))
    rhs = np.zeros(n)
    A[0, 0] = A[-1, -1] = 1
    for i in range(1, n - 1):
        A[i, i - 1], A[i, i], A[i, i + 1] = h[i - 1], 2 * (h[i - 1] + h[i]), h[i]
        rhs[i] = 3 * ((values[i + 1] - values[i]) / h[i] - (values[i] - values[i - 1]) / h[i - 1])
    c = np.linalg.solve(A, rhs)

    def curve(t):
        t = np.clip(np.asarray(t, float), at[0], at[-1])
        i = np.clip(np.searchsorted(at, t, side="right") - 1, 0, n - 2)
        dt = t - at[i]
        b = (values[i + 1] - values[i]) / h[i] - h[i] * (2 * c[i] + c[i + 1]) / 3
        d = (c[i + 1] - c[i]) / (3 * h[i])
        return values[i] + b * dt + c[i] * dt * dt + d * dt ** 3
    return curve


def egg(x, y, z, rx_, ry_, rz_):
    """A ball stretched to these three sizes."""
    k0 = np.sqrt((x / rx_) ** 2 + (y / ry_) ** 2 + (z / rz_) ** 2)
    k1 = np.sqrt((x / (rx_ * rx_)) ** 2 + (y / (ry_ * ry_)) ** 2 + (z / (rz_ * rz_)) ** 2)
    return k0 * (k0 - 1) / np.maximum(k1, F(1e-6))


def rod(x, y, z, a, b, r1, r2):
    """A rod from a to b with round ends, r1 thick at a and r2 at b."""
    bax, bay, baz = (F(v) for v in (b[0] - a[0], b[1] - a[1], b[2] - a[2]))
    l2 = bax * bax + bay * bay + baz * baz
    rr = F(r1 - r2)
    a2 = l2 - rr * rr
    il2 = F(1.0) / l2
    pax, pay, paz = x - F(a[0]), y - F(a[1]), z - F(a[2])
    yy = pax * bax + pay * bay + paz * baz
    zz = yy - l2
    cx, cy, cz = pax * l2 - bax * yy, pay * l2 - bay * yy, paz * l2 - baz * yy
    x2 = cx * cx + cy * cy + cz * cz
    y2, z2 = yy * yy * l2, zz * zz * l2
    k = np.sign(rr) * rr * rr * x2
    d1 = np.sqrt(x2 + z2) * il2 - F(r2)
    d2 = np.sqrt(x2 + y2) * il2 - F(r1)
    d3 = (np.sqrt(x2 * a2 * il2) + yy * rr) * il2 - F(r1)
    return np.where(np.sign(zz) * a2 * z2 > k, d1, np.where(np.sign(yy) * a2 * y2 < k, d2, d3))


def melt(a, b, k):
    """The nearer of two solids, run together where they meet over about k."""
    h = np.clip(F(0.5) + F(0.5) * (b - a) / F(k), 0.0, 1.0)
    return a * h + b * (1 - h) - F(k) * h * (1 - h)


def glide(a):
    """0 below 0, 1 above 1, gliding between."""
    a = np.clip(a, 0.0, 1.0)
    return a * a * (3 - 2 * a)


def below(d, ease):
    """How far below a level something is, given how far down it is from it (d): nothing
    above the level, d below it, and coming on gradually over `ease` each side of it."""
    return np.where(d > ease, d, np.where(d < -ease, 0.0, (d + ease) ** 2 / (4 * ease)))


def mouth_line(x, z):
    """How high the cut between head and jaw is, in the head's own measurements."""
    return F(MOUTH_Y) + F(MOUTH_SLOPE) * z + F(MOUTH_SMILE / (HEAD_RX * HEAD_RX)) * x * x


def notches():
    """How high the notches between the points of the hem are."""
    return HEM_LOW + HEM_LONG * math.cos(math.radians(HEM_SPLAY))


def body_at():
    """The heights the body's cross-sections are given at."""
    return (notches(),) + tuple(BODY_AT)


def head_outline(y):
    """How wide the head is at each height, as a share of its widest."""
    y = np.asarray(y, float)
    n = np.where(y > 0, HEAD_N_UP, HEAD_N_DOWN)
    return np.clip(1 - (np.abs(y) / np.where(y > 0, HEAD_UP, HEAD_DOWN)) ** n, 0.0, 1.0) ** (1 / n)


def ear_outline(t):
    """How wide an ear is at each place along it, as a share of its root."""
    return np.clip(1 - np.asarray(t, float) / EAR_LONG, 0.0, 1.0) ** EAR_BLUNT


def arm_outline(values, end):
    """An arm's thickness or width at each place along it: the values given, rounded over
    above the shoulder and again over the last `end` of the paw."""
    curve = spline(np.array(ARM_AT) * ARM_LONG, values)

    def outline(t):
        t = np.asarray(t, float)
        above = np.clip(-t / ARM_CAP, 0.0, 1.0)
        beyond = np.clip((t - (ARM_LONG - end)) / end, 0.0, 1.0)
        return curve(t) * np.sqrt(np.clip(1 - above * above, 0.0, 1.0) * np.clip(1 - beyond * beyond, 0.0, 1.0))
    return outline


def digits():
    """Its fingers and its thumb: each a short point, as (root, tip, how wide at each), in
    an arm's own measurements (its thickness, how far along it, its width). The fingers
    stand side by side on the end of the paw; the thumb lies along its front edge and
    points down it, and a little forwards."""
    count, apart, long_, fine = FINGERS
    out = []
    for i in range(count):
        z = (i - 0.5 * (count - 1)) * apart
        out.append(((0.0, ARM_LONG - 1.0, z), (0.0, ARM_LONG + long_, 1.08 * z), 0.51 * apart, fine))
    at, long_, thick, fine = THUMB
    t = at * ARM_LONG
    wide = float(spline(np.array(ARM_AT) * ARM_LONG, ARM_WIDE)(t))
    out.append(((0.0, t, wide - 0.8 * thick), (0.0, t + 0.9 * long_, wide + 0.5 * long_), thick, fine))
    return out


SOLIDS, MADE_FROM = {}, {}


def shapes():
    """The solids whose shape is the same in every pose. Each is made once, and made again
    only if the numbers it is made from have been changed."""
    def make(name, numbers, build):
        if MADE_FROM.get(name) != (numbers, Lathe.CELL):
            SOLIDS[name], MADE_FROM[name] = build(), (numbers, Lathe.CELL)
    make("head", (HEAD_RX, HEAD_FRONT, HEAD_BACK, HEAD_UP, HEAD_DOWN, HEAD_N_UP, HEAD_N_DOWN, HEAD_SQUARE),
         lambda: Lathe(-HEAD_DOWN, HEAD_UP, lambda y: HEAD_RX * head_outline(y), lambda y: HEAD_FRONT * head_outline(y), lambda y: HEAD_BACK * head_outline(y),
                       square=HEAD_SQUARE))
    make("ear", (EAR_LONG, EAR_WIDE, EAR_DEEP, EAR_BLUNT, EAR_SINK),
         lambda: Lathe(-EAR_SINK, EAR_LONG, lambda t: EAR_WIDE * ear_outline(t), lambda t: EAR_DEEP * ear_outline(t)))
    def flared(values):
        curve = spline(body_at(), values)

        def outline(y):
            # Below the notches the hem splays outwards; the splay comes on gradually.
            return curve(y) + math.tan(math.radians(HEM_SPLAY)) * below(notches() - np.asarray(y, float), HEM_EASE)
        return outline
    make("body", (BODY_AT, BODY_WIDE, BODY_FRONT, BODY_BACK, HEM_LOW, HEM_LONG, HEM_SPLAY, HEM_EASE),
         lambda: Lathe(HEM_LOW - 8.0, BODY_AT[-1], flared(BODY_WIDE), flared(BODY_FRONT), flared(BODY_BACK)))
    make("arm", (ARM_LONG, ARM_AT, ARM_THICK, ARM_WIDE, ARM_CAP, ARM_END),
         lambda: Lathe(-ARM_CAP, ARM_LONG, arm_outline(ARM_THICK, ARM_END[0]), arm_outline(ARM_WIDE, ARM_END[1])))
    return SOLIDS


# What a surface is: the numbers the painter is given for each pixel.
BODY_M, HEM_M, CAP_M, JAW_M, ROOF_M, FLOOR_M, TONGUE_M, TOOTH_M, EAR_M, ARM_M, FOOT_M, CLAW_M, APPLE_M, STALK_M, LEAF_M = range(15)
BOWL_M, BOWL_RIM_M, HEAP_M, AGUAV_M, AGUAV_BASE_M, CHESTO_M, CHESTO_CAP_M, BLOCK_PINK_M, BLOCK_BLUE_M, BLOCK_GOLD_M = range(15, 25)
BLOCK_MS = {"block_pink": BLOCK_PINK_M, "block_blue": BLOCK_BLUE_M, "block_gold": BLOCK_GOLD_M}
NOWHERE = F(1e5)
HEM_SHARES = np.array(HEM_VARY, np.float32)


class Model:
    """Munchlax in one pose: where each of its parts is, and how far any point is from it."""

    def __init__(self, pose):
        shapes()
        p = dict(BASE, **pose)
        self.pose = p
        # The whole of it: squashed about the floor, tipped about a point above the floor,
        # turned to face somewhere, and put down.
        s = p["squash"]
        stretch = np.diag([1 + 0.55 * s, 1 - s, 1 + 0.55 * s])
        tip = rz(-p["lean"]) @ rx(p["tip"])
        ground = Frame(ry(p["yaw"]), (p["x"], p["y"], p["z"])).then(tip, about=(0, p["pivot"], 0))
        root = ground.then(stretch)
        # What is above its feet. `rock` leans it as we see it, whichever way it faces, so
        # it is a turn about our line of sight, put into the terms of the frame it is in.
        turn_ = np.linalg.inv(root.M) @ rz(-p["rock"]) @ root.M @ rz(-p["sway"]) @ rx(p["bow"]) @ ry(p["twist"])
        torso = root.then(turn_, t=(0, p["ride"], 0), about=HIP)
        breath = 1 + 0.03 * p["breath"]
        fat = p["plump"]
        self.body = torso.then(np.diag([breath * (1 + 0.5 * fat), 1 - 0.3 * fat, breath * (1 + 0.5 * fat)]), t=(0, -p["crouch"], 0), about=HIP).ready()
        upper = torso.then(t=(0, -p["crouch"], 0))
        hs = p["head_squash"]
        head = upper.then(ry(p["head_yaw"]) @ rz(-p["head_tilt"]) @ rx(p["head_nod"]), about=NECK)
        head = head.then(t=HEAD).then(np.diag([1 + 0.5 * hs, 1 - hs, 1 + 0.5 * hs]))
        gape = p["mouth"] * GAPE
        hinge = (0.0, MOUTH_Y, 0.0)
        self.gape = gape
        self.head, self.upper = head, upper
        self.cap = head.then(rx(-(1 - JAW_SHARE) * gape), about=hinge).ready()
        self.jaw = head.then(rx(JAW_SHARE * gape), about=hinge).ready()

        # The ears: each a frame at its root, its own axis upwards.
        self.ears = []
        for side, (out, back) in zip((-1, 1), p["ears"]):
            at = (side * EAR_ROOT[0], EAR_ROOT[1], EAR_ROOT[2])
            self.ears.append(self.cap.then(rz(-side * (EAR_LEAN[0] + out)) @ rx(-(EAR_LEAN[1] + back)), t=at).ready())

        # The teeth: rods, each as (from, to, how thick at each end), in the jaw's own measurements.
        self.teeth = []
        for side in (-1, 1):
            def front(y):
                """How far forward the front of the head is at a height, so far out from the middle."""
                across = float(head_outline(y))
                return HEAD_FRONT * across * math.sqrt(max(0.0, 1 - (TOOTH[0] / (HEAD_RX * across)) ** 2))
            # How high the line of the mouth is where it meets the front of the head, so far out from the middle.
            yb = MOUTH_Y + MOUTH_SMILE * (TOOTH[0] / HEAD_RX) ** 2
            for _ in range(3):
                yb = MOUTH_Y + MOUTH_SLOPE * front(yb) + MOUTH_SMILE * (TOOTH[0] / HEAD_RX) ** 2
            # A tooth lies against the head above the line of the mouth, and is flat: it is
            # worked out as a cone and then pressed thin, front to back, about where it stands.
            self.teeth.append(((side * TOOTH[0], yb - 0.3 * TOOTH[1], front(yb) + 0.2),
                               (side * TOOTH[0] * 0.97, yb + TOOTH[2], front(yb + TOOTH[2]) + 0.2), TOOTH[1], 0.5))
        self.tooth_ball = (self.jaw.at((0.0, MOUTH_Y + 0.5 * TOOTH[2], HEAD_FRONT * 0.8)), TOOTH[0] + TOOTH[2] + 0.5 * HEAD_FRONT)
        self.tooth_at = F(0.5 * (self.teeth[0][0][2] + self.teeth[0][1][2]))

        # The arms: each a frame at its shoulder, its own axis running down the arm.
        self.arms, self.bends, self.palms, self.palm_ways = [], [], [], []
        self.digits = digits()
        for side, key in ((-1, "arm_l"), (1, "arm_r")):
            raised, forward, across, bent, rolled = p[key]
            turn_ = ry(-side * across) @ rx(-(ARM_FORWARD + forward)) @ rz(side * (ARM_OUT + raised)) @ ry(-side * (ARM_ROLL + rolled))
            sh = (side * SHOULDER[0], SHOULDER[1], SHOULDER[2])
            # In the arm's own measurements x is its thickness, outwards; y runs back up
            # the arm, so "along the arm" is -y; z is its width, forwards.
            frame = upper.then(turn_ @ np.diag([side, 1.0, 1.0]), t=sh).ready()
            self.arms.append(frame)
            bend = math.tan(math.radians(ARM_BENT + bent)) / ((1 - ELBOW) * ARM_LONG)
            self.bends.append(F(bend))
            # The middle of its hand, on the side of it that is towards its body.
            self.palms.append(frame.at((-0.5 * ARM_THICK[3], -0.88 * ARM_LONG, bend * ((0.88 - ELBOW) * ARM_LONG) ** 2)))
            self.palm_ways.append(frame.way((-1.0, 0.0, 0.0)) / np.linalg.norm(frame.way((-1.0, 0.0, 0.0))))

        self.feet = []
        for side, (out, up, fwd, toes, splay) in zip((-1, 1), (p["foot_l"], p["foot_r"])):
            at = (side * (FOOT[0] + out), FOOT[1] + up, FOOT[2] + fwd)
            self.feet.append(ground.then(ry(side * (FOOT_OUT + splay)) @ rx(-toes), t=at).ready())
        self.hem = (F(p["hem"][0]), F(p["hem"][1]))
        self.bare = False                                   # with this set, its teeth are left out: they throw no shadows
        # Sunk down over its feet, its hem stays where it is and the lower half of its body
        # is squashed shorter by as much (or, pulled up, stretched).
        self.settle = min(1.0, max(-0.4, p["crouch"] / (0.5 * (BODY_AT[2] - HEM_LOW))))
        self.things = []
        for kind, at, size_, turn_, roll_, *_ in p["things"]:
            self.things.append((kind, Frame(ry(turn_) @ rz(roll_) * size_, at).ready(), size_))

        # Balls that between them hold all of it, for knowing which pixels to look at and
        # which points a part could matter to.
        reach = max(BODY_WIDE[0], BODY_FRONT[0], BODY_BACK[0]) + HEM_LONG * math.sin(math.radians(HEM_SPLAY))
        self.bounds = [(self.body.at((0, 0.45 * BODY_AT[-1], 0)), (reach + 22) * (1 + abs(s) + abs(fat))),
                       (self.cap.at((0, 6, 0)), 1.06 * max(HEAD_RX, HEAD_FRONT, HEAD_BACK, HEAD_UP) * (1 + abs(hs))),
                       (self.jaw.at((0, -8, 0)), 1.06 * max(HEAD_RX, HEAD_FRONT, HEAD_BACK))]
        self.ear_balls = [(e.at((0, EAR_LONG * 0.42, 0)), EAR_LONG * 0.6 + 3) for e in self.ears]
        self.arm_balls = [(a.at((0, -ARM_LONG * 0.5, 0)), ARM_LONG * 0.62 + FINGERS[2] + 14) for a in self.arms]
        self.foot_balls = [(f.at((0, 6, 6)), max(FOOT_R) + 14) for f in self.feet]
        self.bounds += self.ear_balls + self.arm_balls + self.foot_balls
        self.bounds += [(f.at((0, 0.2, 0)), 1.6 * size_) for _, f, size_ in self.things]

    # ---- how far a point is from it

    def far(self, x, y, z, what=False):
        """How far each point is from the surface; with `what`, also which part is nearest
        there, as one of the numbers above."""
        kind = np.zeros(x.shape, np.int8) if what else None

        # The body: its hem cut into points, and hollow underneath.
        bx, by, bz = self.body.local(x, y, z)
        notch = notches()
        hang = np.clip((F(notch + 30.0) - by) / F(notch + 30.0), 0.0, 1.2) ** 2
        bx, bz = bx - self.hem[0] * hang, bz - self.hem[1] * hang
        short = F(1 - 0.5 * self.settle)
        tight = F(min(1.0, float(short)))                   # distances are so much shorter where it is squashed
        mid = F(BODY_AT[2])
        nearer = F(1.0)
        if self.settle:
            nearer = tight + (1 - tight) * glide((by - (mid - F(10.0))) / F(20.0))
            by = by - F(1 / float(short) - 1) * below(mid - by, 10.0)
        solid = SOLIDS["body"]
        deep = solid.deep(by, bz)
        bell = solid.far(bx, by, bz, deep) * nearer
        under = np.maximum(bell + F(HEM_THICK), (by - F(notch + 14.0)) * tight)
        turn_ = np.arctan2(bx, bz / deep) * F(HEM_POINTS / (2 * math.pi)) + F(0.5)
        which = np.floor(turn_ + F(0.5))                    # which point of the hem each place is on
        saw = 2 * np.abs(turn_ - which)
        tip = F(notch) - F(notch - HEM_LOW) * HEM_SHARES[which.astype(np.int32) % HEM_POINTS]
        cut = (tip + (F(notch) - tip) * saw - by) * F(0.5) * tight
        inner = np.maximum(-under, cut)
        best = np.maximum(bell, inner) * self.body.shrink
        if what:
            self.body_at = (bx, by, bz)
            kind[...] = np.where(inner > bell, HEM_M, BODY_M)

        def take(d, m, soft=None):
            nonlocal best
            if what:
                kind[d < best] = m
            best = np.minimum(best, d) if soft is None else melt(best, d, soft)

        def close(ball, margin=0.0):
            """Which points are near enough to a ball for what is inside it to matter."""
            centre, reach = ball
            dx, dy, dz = x - F(centre[0]), y - F(centre[1]), z - F(centre[2])
            return dx * dx + dy * dy + dz * dz < (np.maximum(best, 0) + F(reach + margin)) ** 2

        # The head and the jaw, which are one solid until the mouth opens.
        head = SOLIDS["head"]
        hx, hy, hz = self.cap.local(x, y, z)
        ball = head.far(hx, hy, hz)
        if self.gape < 0.01:
            cap_d = ball * self.cap.shrink
            best = np.maximum(best, -cap_d - F(1.0))        # the top of the body stops where the head begins
            if what:
                self.cap_at = (hx, hy, hz)
                line = mouth_line(hx, hz)
                kind[(cap_d < best) & (hy >= line)] = CAP_M
                kind[(cap_d < best) & (hy < line)] = JAW_M
            best = np.minimum(best, cap_d)
        else:
            jx, jy, jz = self.jaw.local(x, y, z)
            ball_j = head.far(jx, jy, jz)
            # The top of the body stops where the head begins, or it would show in its open mouth.
            best = np.maximum(best, -np.minimum(ball * self.cap.shrink, ball_j * self.jaw.shrink) - F(1.0))
            roof = (mouth_line(hx, hz) - hy) * F(0.92)
            cap_d = np.maximum(ball, roof) * self.cap.shrink
            if what:
                self.cap_at = (hx, hy, hz)
                kind[cap_d < best] = CAP_M
                kind[(cap_d < best) & (roof > ball)] = ROOF_M
            best = np.minimum(best, cap_d)
            floor_ = (jy - mouth_line(jx, jz)) * F(0.92)
            jaw_d = np.maximum(ball_j, floor_) * self.jaw.shrink
            if what:
                kind[jaw_d < best] = JAW_M
                kind[(jaw_d < best) & (floor_ > ball_j)] = FLOOR_M
                self.jaw_at = (jx, jy, jz)
            best = np.minimum(best, jaw_d)
            lie = mouth_line(F(0.0), F(14.0))
            take(egg(jx, jy - (lie - F(4.5)), jz - F(12.0), F(0.48 * HEAD_RX), F(8.5), F(0.52 * HEAD_FRONT)) * self.jaw.shrink, TONGUE_M)

        # Its teeth stand on its jaw, and are cut off flat where they meet the line of its
        # mouth, so each is a point with its base on the line.
        near = close(self.tooth_ball)
        if near.any() and not self.bare:
            tx, ty, tz = self.jaw.local(x[near], y[near], z[near])
            d = np.full(x.shape, NOWHERE)
            flat = self.tooth_at + (tz - self.tooth_at) * F(TOOTH_FLAT)
            both = np.minimum(rod(tx, ty, flat, *self.teeth[0]), rod(tx, ty, flat, *self.teeth[1])) * F(1 / TOOTH_FLAT)
            d[near] = np.maximum(both, mouth_line(tx, tz) - F(0.4) - ty) * self.jaw.shrink
            take(d, TOOTH_M)

        ears = np.full(x.shape, NOWHERE)
        for frame, ball_ in zip(self.ears, self.ear_balls):
            near = close(ball_, 8.0)
            if near.any():
                ex, ey, ez = frame.local(x[near], y[near], z[near])
                ears[near] = np.minimum(ears[near], SOLIDS["ear"].far(ex, ey, ez) * frame.shrink)
        if what:
            kind[ears < best] = EAR_M
        best = np.minimum(best, melt(cap_d, ears, 2.5))

        arms = np.full(x.shape, NOWHERE)
        join = np.full(x.shape, F(1.5))                     # how far an arm and the body run together where they meet
        for frame, ball_, bend in zip(self.arms, self.arm_balls, self.bends):
            near = close(ball_, 6.0)
            if not near.any():
                continue
            ax, ay, az = frame.local(x[near], y[near], z[near])
            t = -ay
            if bend:
                # Bent at the elbow: beyond it, the arm is carried forwards, more the further along.
                az = az - bend * np.maximum(t - F(ELBOW * ARM_LONG), 0.0) ** 2
            # The end of the paw slants, shorter at its front edge than at its back.
            t = t + F(PAW_SLANT) * az * glide((t - F(0.6 * ARM_LONG)) / F(0.4 * ARM_LONG))
            d = SOLIDS["arm"].far(ax, t, az)
            for root, tip, thick, fine in self.digits:      # its fingers and its thumb grow out of the paw, and are flat as it is
                d = melt(d, rod(ax * F(DIGIT_FLAT), t, az, root, tip, thick, fine) * F(1 / DIGIT_FLAT), 1.0)
            d = d * F(0.96)
            arms[near] = np.minimum(arms[near], d * frame.shrink)
            # At the shoulder the arm runs smoothly out of the body; further down there is a crease between them.
            join[near] = np.maximum(join[near], F(1.5) + F(ARM_JOIN - 1.5) * (1 - glide(t / F(0.4 * ARM_LONG))))
        take(arms, ARM_M, join)

        for foot, ball_ in zip(self.feet, self.foot_balls):
            near = close(ball_)
            if not near.any():
                continue
            fx, fy, fz = foot.local(x[near], y[near], z[near])
            d = np.full(x.shape, NOWHERE)
            d[near] = np.maximum(egg(fx, fy, fz, F(FOOT_R[0]), F(FOOT_R[1]), F(FOOT_R[2])), -fy)
            take(d, FOOT_M)
            cx = fx - F(CLAW[0]) * np.clip(np.round(fx / F(CLAW[0])), -1, 1)
            d = np.full(x.shape, NOWHERE)
            d[near] = np.maximum(rod(cx, fy, fz, (0, CLAW[5], CLAW[3]), (0, CLAW[2] + 0.2, CLAW[4]), CLAW[1], CLAW[2]), -fy)
            take(d, CLAW_M)

        for what_, frame, size_ in self.things:
            if what_ == "apple":
                ax, ay, az = frame.local(x, y, z)
                r = np.sqrt(ax * ax + az * az)
                # Round, with a dip in the top where the stalk grows from.
                d = (np.sqrt(ax * ax + (ay * F(1.08)) ** 2 + az * az) - F(1.0) + F(0.16) * np.exp(-(r / F(0.3)) ** 2) * (ay > 0)) * F(0.8)
                take(d * frame.shrink, APPLE_M)
                take(rod(ax, ay, az, (0, 0.72, 0), (0.1, 1.2, 0), 0.07, 0.06) * frame.shrink, STALK_M)
                take(egg(ax - F(0.34), ay - F(1.02), az, F(0.3), F(0.05), F(0.16)) * frame.shrink, LEAF_M)
                continue
            # The bowl and what is in it are small, and there may be a dozen of them: each
            # is asked about only for the points near it.
            near = close((frame.t, 1.9 * size_))
            if not near.any():
                continue
            ax, ay, az = frame.local(x[near], y[near], z[near])

            def put(d, m):
                all_ = np.full(x.shape, NOWHERE)
                all_[near] = d * frame.shrink
                take(all_, m)
            if what_ == "bowl":
                # The lower half of a flattened ball, hollowed out, standing on a flat
                # bottom, with a round lip along its rim. Its bottom is at 0 and its rim at 0.62.
                r = np.sqrt(ax * ax + az * az)
                outer = np.maximum(egg(ax, ay - F(0.62), az, F(1.0), F(0.62), F(1.0)), ay - F(0.62))
                inner = egg(ax, ay - F(0.62), az, F(0.88), F(0.5), F(0.88))
                put(np.maximum(np.maximum(outer, -inner), F(0.05) - ay) * F(0.85), BOWL_M)
                put(np.sqrt((r - F(0.95)) ** 2 + (ay - F(0.62)) ** 2) - F(0.08), BOWL_RIM_M)
            elif what_ == "heap":
                # What the bowl is heaped with, under the berries: a low mound, which sinks
                # into the bowl as it is eaten (the clip moves it down).
                put(np.maximum(egg(ax, ay, az, F(0.86), F(0.36), F(0.86)), -ay - F(0.3)) * F(0.8), HEAP_M)
            elif what_ == "aguav":
                # Round below and drawn up to a point, with a pale base.
                tip = rod(ax, ay, az, (0, 0.5, 0), (0, 1.3, 0), 0.52, 0.07)
                put(melt(egg(ax, ay, az, F(0.95), F(1.0), F(0.95)), tip, 0.25) * F(0.85), AGUAV_M)
                put(egg(ax, ay + F(0.66), az, F(0.7), F(0.42), F(0.7)) * F(0.85), AGUAV_BASE_M)
            elif what_ == "chesto":
                # Squat and round, with a tan cap and a stub of stalk on it.
                put(egg(ax, ay, az, F(1.0), F(0.86), F(1.0)) * F(0.85), CHESTO_M)
                cap = np.minimum(egg(ax, ay - F(0.52), az, F(0.72), F(0.46), F(0.72)), rod(ax, ay, az, (0, 0.8, 0), (0.06, 1.2, 0), 0.13, 0.09))
                put(cap * F(0.85), CHESTO_CAP_M)
            elif what_ in BLOCK_MS:
                # A cube with its edges rounded off.
                qx, qy, qz = np.abs(ax) - F(0.6), np.abs(ay) - F(0.6), np.abs(az) - F(0.6)
                out = np.sqrt(np.maximum(qx, 0) ** 2 + np.maximum(qy, 0) ** 2 + np.maximum(qz, 0) ** 2)
                put(out + np.minimum(np.maximum(qx, np.maximum(qy, qz)), 0) - F(0.2), BLOCK_MS[what_])
        return (best, kind) if what else best


BASE = dict(
    x=0.0, y=0.0, z=0.0,                 # where it is: across, up off the floor, and towards us
    yaw=0.0,                             # which way it faces, in degrees: 0 is straight at us, 90 is side on, facing right
    lean=0.0, tip=0.0, pivot=0.0,        # the whole of it leant to our right, and tipped forwards, about a point this high
    squash=0.0,                          # shorter and wider (positive), or taller and thinner
    sway=0.0, bow=0.0, twist=0.0,        # what is above its feet: leant to its own left, bowed forwards, turned on its hips
    rock=0.0,                            # and leant to our right as we see it, whichever way it faces
    crouch=0.0,                          # sunk down over its feet, in units: the lower half of its body squashes, its hem stays
    ride=0.0,                            # lifted over its feet, in units. A clip does not set this: see `stand`
    breath=0.0, plump=0.0,               # its body swollen with a breath, and squashed out fat
    head_yaw=0.0, head_nod=0.0, head_tilt=0.0,   # its head turned to our right of its body, nodded down, tipped to our right
    head_squash=0.0,                     # its head squashed shorter and wider
    mouth=0.0,                           # how far its mouth is open, 0 to 1
    eyes=((0.0, 0.0), (0.0, 0.0)),       # for each eye, how far its upper lid is down and its lower lid up, 0 to 1
    look=(0.0, 0.0), pupil=1.0,          # where its pupils have gone to, in units right and up, and how big they are
    ears=((0.0, 0.0), (0.0, 0.0)),       # each ear swung outwards and backwards, in degrees
    arm_l=(0.0, 0.0, 0.0, 0.0, 0.0),     # each arm: raised out sideways, swung forwards, brought across its front, bent
    arm_r=(0.0, 0.0, 0.0, 0.0, 0.0),     # at the elbow, and rolled about its own length, in degrees
    foot_l=(0.0, 0.0, 0.0, 0.0, 0.0),    # each foot: moved out, up and forwards, in units; its toes tipped up, and
    foot_r=(0.0, 0.0, 0.0, 0.0, 0.0),    # turned outwards, in degrees
    hem=(0.0, 0.0),                      # the hem of its fur swung to its left and forwards, in units
    things=(),                           # solid things beside it: (what, where, how big, turned, rolled), and
                                         # optionally True if it holds it, so that it goes with it when it is stood
    fx=(),                               # flat things drawn over it or behind it
    flash=0.0,                           # how far the whole of it is lit to white, 0 to 1
)
# A clip may also set `still`: 1 stops the springs at that moment, and less slows them.
# `springs` takes it out of the pose again.


# ---------------------------------------------------------------- drawing

class Eye:
    """Where we look from: a point in front of it, looking at it level or a little down."""

    def __init__(self, up=None, far=None, down=None):
        up, far, down = (CAM_UP if up is None else up), (CAM_FAR if far is None else far), (CAM_DOWN if down is None else down)
        a = math.radians(down)
        self.at = np.array([0.0, up, far])
        self.ahead = np.array([0.0, -math.sin(a), -math.cos(a)])
        self.across = np.array([1.0, 0.0, 0.0])
        self.above = np.array([0.0, math.cos(a), -math.sin(a)])
        self.far = far
        # The pack's anchor, which the app puts on the floor of the desktop, is the lowest
        # thing we see of it as it stands: the front of its hem. Seen from a little above,
        # that is lower in the picture than its feet are. Everything is measured from there.
        self.floor = self.flat((0.0, HEM_LOW, BODY_FRONT[0] + HEM_LONG * math.sin(math.radians(HEM_SPLAY))))[:2]

    def flat(self, point):
        """Where a point of the room is seen, in units across and up from straight ahead
        (a unit being what a unit of the room looks like at its middle), and how deep."""
        v = np.asarray(point, float) - self.at
        deep = v @ self.ahead
        return self.far * (v @ self.across) / deep, self.far * (v @ self.above) / deep, deep

    def seen(self, point):
        """Where a point of the room is on the sheet: across and up from the anchor."""
        x, y, deep = self.flat(point)
        return x - self.floor[0], y - self.floor[1], deep

    def lines(self, sx, sy):
        """The lines of sight through these places on the sheet, as directions one long."""
        fx, fy = sx + F(self.floor[0]), sy + F(self.floor[1])
        d = [self.ahead[i] * self.far + self.across[i] * fx + self.above[i] * fy for i in range(3)]
        k = 1 / np.sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2])
        return (d[0] * k).astype(np.float32), (d[1] * k).astype(np.float32), (d[2] * k).astype(np.float32)


EYE_ = None


def eye():
    global EYE_
    if EYE_ is None:
        EYE_ = Eye()
    return EYE_


def seen(point):
    return eye().seen(point)


class Coat:
    """What the surface is painted with at each of some points: its colour in full light,
    half way, and in shade; how strongly the warm light on its edges shows on it; and how
    much of it is ink, which the light does not change."""

    def __init__(self, n):
        self.lit, self.mid, self.dark = (np.zeros((n, 3), np.float32) for _ in range(3))
        self.rim, self.ink = np.zeros(n, np.float32), np.zeros(n, np.float32)
        self.left = np.ones(n, np.float32)                  # how much of the dim light on its upper left edges it takes

    def stops(self, colours):
        lit, dark = colours[0], colours[1]
        return lit, (colours[2] if len(colours) > 2 else dark + (lit - dark) * F(0.45)), dark

    def fill(self, where, colours, rim=0.0):
        self.lit[where], self.mid[where], self.dark[where] = self.stops(colours)
        self.rim[where] = rim

    def lay(self, amount, colours, rim=0.0, ink=0.0):
        """Lays a colour over what is there, as much as `amount` says at each point. A
        single colour is ink: it is the same in light and shade."""
        if isinstance(colours, np.ndarray):
            colours, ink = (colours, colours), 1.0
        a = amount[:, None]
        for mine, theirs in zip((self.lit, self.mid, self.dark), self.stops(colours)):
            mine += (theirs - mine) * a
        self.rim += (rim - self.rim) * amount
        self.ink += (ink - self.ink) * amount


def paint(model, x, y, z):
    """What the surface is painted with at these points, and how deep in its mouth each is."""
    _, kind = model.far(x, y, z, what=True)
    n = len(x)
    coat = Coat(n)
    deep = np.ones(n, np.float32)
    coat.fill((kind == BODY_M) | (kind == CAP_M) | (kind == EAR_M) | (kind == ARM_M), TEAL, 1.0)
    coat.fill(kind == HEM_M, INSIDE)
    coat.fill(kind == JAW_M, JAW, 1.0)
    coat.fill(kind == FOOT_M, CREAM, 1.0)
    coat.fill(kind == TOOTH_M, WHITE, 0.6)
    coat.fill(kind == CLAW_M, CLAW_WHITE, 0.6)
    coat.fill((kind == ROOF_M) | (kind == FLOOR_M), MOUTH)
    coat.fill(kind == TONGUE_M, TONGUE)
    coat.fill(kind == APPLE_M, RED, 0.8)
    coat.fill(kind == STALK_M, STALK)
    coat.fill(kind == LEAF_M, LEAF, 0.5)
    for m, colours, rim in ((BOWL_M, BOWL, 0.7), (BOWL_RIM_M, BOWL_RIM, 0.7), (HEAP_M, HEAP, 0.4), (AGUAV_M, AGUAV, 0.7),
                            (AGUAV_BASE_M, AGUAV_BASE, 0.6), (CHESTO_M, CHESTO, 0.7), (CHESTO_CAP_M, CHESTO_CAP, 0.6)):
        coat.fill(kind == m, colours, rim)
    for name, m in BLOCK_MS.items():
        coat.fill(kind == m, BLOCKS[name], 0.7)
    amount = np.zeros(n, np.float32)

    def edge(inside, soft):
        """1 inside a shape, 0 outside, gliding over `soft` units: `inside` is how far in."""
        return glide(inside / F(soft) + F(0.5))

    def lay(where, a, colours, rim=0.0):
        amount[:] = 0
        amount[where] = a
        coat.lay(amount, colours, rim)

    # The patch on its belly: a round of cream, soft at its edge.
    bx, by, bz = model.body_at
    # The points of the hem splay, so the whole upper face of one is turned from us; the
    # dim light on its upper left edges would turn them pink, and is kept for higher up.
    body = kind == BODY_M
    coat.left[body] = glide((by[body] - F(notches())) / F(32.0))
    on = body & (bz > 0)
    if on.any():
        r = np.sqrt(((bx[on] - PATCH[0]) / PATCH[2]) ** 2 + ((by[on] - PATCH[1]) / PATCH[3]) ** 2)
        lay(on, edge((1 - r) * min(PATCH[2], PATCH[3]), SOFT), CREAM, 1.0)

    # What is on its head: the line of its mouth, the spot on top, and its eyes.
    hx, hy, hz = model.cap_at
    cap = kind == CAP_M
    if model.gape < 0.01:
        both = cap | (kind == JAW_M)
        below = mouth_line(hx[both], hz[both]) - hy[both]
        lay(both, edge(below, 2.2), JAW, 1.0)
        # The line itself is dark at the front, and only a faint seam round the back.
        lay(both, edge(CREASE - np.abs(below), 0.7) * (F(0.12) + F(0.78) * glide(hz[both] / F(HEAD_FRONT) + F(0.5))), SEAM)
    spot = cap & (hy > 0.5 * HEAD_UP)
    if spot.any():
        r = np.sqrt(((hx[spot] - SPOT[0]) / SPOT[2]) ** 2 + ((hz[spot] - SPOT[1]) / SPOT[3]) ** 2)
        lay(spot, edge((1 - r) * min(SPOT[2], SPOT[3]), 2.2), CREAM, 1.0)
    if model.gape >= 0.01:
        # The mouth is in front of the line it opens about. Behind that line the two cut
        # faces stick out past each other a little, and what shows of them there is the
        # outside of its head: fur above, jaw below.
        jz = model.jaw_at[2]
        roof, floor_ = (kind == ROOF_M) & (hz >= 0), (kind == FLOOR_M) & (jz >= 0)
        coat.fill((kind == ROOF_M) & ~roof, TEAL, 1.0)
        coat.fill((kind == FLOOR_M) & ~floor_, JAW, 1.0)
        # Inside its mouth it gets darker the further back it goes.
        inside = roof | floor_ | (kind == TONGUE_M)
        deep[inside] = np.clip(0.42 + 0.58 * (jz[inside] + 30.0) / 80.0, 0.3, 1.0)
        deep[roof] *= 0.6
    look, big = model.pose["look"], model.pose["pupil"]
    lean = math.radians(EYE_LEAN)
    for side, (upper, lower) in zip((-1, 1), model.pose["eyes"]):
        near = cap & (hz > 0) & (np.abs(hx - side * EYE[0]) < EYE_A + EYE_B * 0.4 + 3) & (np.abs(hy - EYE[1]) < EYE_B + 3)
        if not near.any():
            continue
        # The eye's own across and up: it leans outwards at the top.
        dx, dy = hx[near] - F(side * EYE[0]), hy[near] - F(EYE[1])
        ex = dx * F(math.cos(lean)) - dy * F(side * math.sin(lean))
        ey = dy * F(math.cos(lean)) + dx * F(side * math.sin(lean))
        f = np.sqrt((ex / F(EYE_A)) ** 2 + (ey / F(EYE_B)) ** 2)
        inside = (1 - f) * F(EYE_A)                         # how far inside the white, about
        lay(near, edge(inside + EYE_RIM, 0.9), LINE)
        white = edge(inside, 0.7)
        lay(near, white, EYE_WHITE, 0.4)
        px_, py_ = F(-side * PUPIL_AT[0] + look[0]), F(PUPIL_AT[1] + look[1])
        g = np.sqrt(((ex - px_) / F(PUPIL[0] * big)) ** 2 + ((ey - py_) / F(PUPIL[1] * big)) ** 2)
        lay(near, white * edge((1 - g) * F(PUPIL[0] * big), 0.5), PUPIL_INK)
        if upper > 0.02 or lower > 0.02:
            # Lids: fur, the same as the fur round the eye, drawn down over it from above or
            # up from below, the line round the eye and all, with one dark line along the
            # lid's edge. Shut from above, that line is the lower edge of the eye, a curve
            # that sags; shut from below, as when it smiles, it is the upper edge, an arch.
            arc = np.sqrt(np.clip(1 - (ex / F(EYE_A + EYE_RIM)) ** 2, 0.0, 1.0))
            tall = F(EYE_B + EYE_RIM)
            top = tall * F(1 - 2 * upper) * arc if upper > 0.02 else tall * 2 + 0 * arc
            low = -tall * F(1 - 2 * lower) * arc if lower > 0.02 else -tall * 2 + 0 * arc
            # A half-shut upper lid lies level across the head, a little lower at its outer
            # end, which looks sleepy; leaning as the eye does it would look cross. Only as
            # it shuts does it come round to the eye's own lower edge.
            own = F(min(1.0, max(0.0, (upper - 0.6) / 0.4)) ** 2)
            uy = ey * own + (dy + F(LID_DROOP * side) * dx) * (1 - own)
            whole = edge(inside + F(EYE_RIM + 0.6), 0.9)
            lay(near, whole * np.maximum(edge(uy - top, 0.6), edge(low - ey, 0.6)), TEAL, 1.0)
            thick = F(0.5) + F(0.75 * LID_LINE) * np.clip(arc * 1.4, 0.0, 1.0)
            line = np.maximum(edge(thick - np.abs(uy - top), 0.5), edge(thick - np.abs(ey - low), 0.5))
            lay(near, edge(inside + F(EYE_RIM + 0.9), 0.9) * line * np.clip(arc * 3.0, 0.0, 1.0), LINE)
    return coat, deep


class Sheet:
    """A grid of pixels to draw on: where its top left corner is, in units across and up
    from the anchor, how many pixels there are to a unit, and how many across and down."""

    def __init__(self, left, top, per, wide, high):
        self.left, self.top, self.per, self.wide, self.high = left, top, per, wide, high

    def places(self, rows, cols, step=1):
        """Where the middles of these pixels are (or of blocks of `step` pixels)."""
        return (self.left + (cols.astype(np.float32) + 0.5) * F(step / self.per),
                self.top - (rows.astype(np.float32) + 0.5) * F(step / self.per))


def meet(model, view, sheet):
    """Finds what each pixel of a sheet sees: follows its line of sight from the eye, a
    step at a time, each step as long as the nearest surface is far, until it is on a
    surface or has gone past them all. Gives the pixels that met the model (their rows and
    columns), the lines of sight through them, and how far along each the model is.

    It is done twice. First for blocks of pixels, each as a cone as wide as the block,
    stopped as soon as anything is inside the cone: no pixel of a block can meet anything
    nearer than that, and a block whose cone meets nothing is all background. Then for the
    pixels of the blocks that are left, each starting where its block's cone stopped."""
    block = 4
    wide, high = -(-sheet.wide // block), -(-sheet.high // block)
    todo = np.zeros((high, wide), bool)
    near, far_ = 1e9, -1e9
    per = sheet.per / block
    for centre, r in model.bounds:
        cx, cy, deep = view.seen(centre)
        if deep - r < 1:
            continue
        near, far_ = min(near, deep - r), max(far_, deep + r)
        big = r * view.far / (deep - r) * 1.02 + 1 / per
        c0, c1 = int(max(0, (cx - big - sheet.left) * per)), int(min(wide, (cx + big - sheet.left) * per + 1))
        r0, r1 = int(max(0, (sheet.top - cy - big) * per)), int(min(high, (sheet.top - cy + big) * per + 1))
        if c0 >= c1 or r0 >= r1:
            continue
        xs = sheet.left + (np.arange(c0, c1, dtype=np.float32) + 0.5) / per - cx
        ys = sheet.top - (np.arange(r0, r1, dtype=np.float32) + 0.5) / per - cy
        todo[r0:r1, c0:c1] |= xs[None, :] ** 2 + ys[:, None] ** 2 < big * big
    if near > far_:
        none = np.zeros(0, np.int64)
        return none, none, (np.zeros(0, np.float32),) * 3, np.zeros(0, np.float32)
    far_ = far_ * 1.15
    ex, ey, ez = (F(v) for v in view.at)

    def walk(dx, dy, dz, t, cone, most):
        """Steps each line on from t. With `cone`, a line stops when the model is within
        that share of how far along it is; without, when it is on the model."""
        live = np.arange(len(dx))
        hit = np.zeros(len(dx), bool)
        for step in range(most + 240):
            tl = t[live]
            d = model.far(ex + dx[live] * tl, ey + dy[live] * tl, ez + dz[live] * tl)
            reach = tl * cone if cone else fine
            on = d < reach
            hit[live[on]] = True
            go = ~on
            t[live[go]] = tl[go] + np.maximum(d[go], fine * F(0.5)) * F(0.86)
            live = live[go]
            live = live[t[live] < far_]
            # A line that skims along a surface gets on very slowly. After `most` steps
            # only those are left, and they are given a good many more; a block's cone is
            # not: it is taken to have met something, which costs only a little time.
            if not len(live) or (cone and step >= most):
                break
        hit[live] = True
        return hit

    fine = F(0.5 / sheet.per)
    rows, cols = np.nonzero(todo)
    lines = view.lines(*sheet.places(rows, cols, block))
    t = np.full(len(rows), F(max(near, 1.0)))
    cone = F(0.76 * block / sheet.per / view.far * 1.08)
    found = walk(*lines, t, cone, 80)
    start = np.zeros((high, wide), np.float32)
    start[rows[found], cols[found]] = np.maximum(t[found] * (1 - 1.5 * cone), max(near, 1.0))
    start = np.repeat(np.repeat(start, block, axis=0), block, axis=1)[:sheet.high, :sheet.wide]
    rows, cols = np.nonzero(start)
    lines = view.lines(*sheet.places(rows, cols))
    t = start[rows, cols]
    hit = walk(*lines, t, None, 72)
    return rows[hit], cols[hit], tuple(v[hit] for v in lines), t[hit]


def shade(coat, right, up, facing, towards, open_, sun):
    """The colours of a surface as the light falls on it. For each point: how far it faces
    to our right and up, as we see it; how squarely it faces us (1) or is turned edge on
    (0); how far it faces the light; how open it is to the light (1) or shut in, in a
    crease or under something (0); and how much of the light reaches it past whatever
    stands in the way.

    It is soft: there is no line between light and shade. A surface comes into the light
    gradually as it turns to it, and goes from its shade colour, which is bluer as well as
    darker, through its half-way colour to its lit one. A place that is shut in, or in a
    shadow, goes to its shade colour too, and a tight crease darker and bluer still. Then
    a warm light is laid over the edges that face up and to the right, a dim one over
    those on the upper left, and its very edge is darkened, as a drawn line would."""
    lit = glide((towards - TURN[0]) / (TURN[1] - TURN[0])) * (TURN[2] + (1 - TURN[2]) * np.clip(towards, 0.0, 1.0))
    lit = lit * glide((open_ - SHUT_IN[0]) / (SHUT_IN[1] - SHUT_IN[0])) * sun
    lit = lit[:, None]
    colour = np.where(lit < 0.45, coat.dark + (coat.mid - coat.dark) * (lit / F(0.45)), coat.mid + (coat.lit - coat.mid) * ((lit - F(0.45)) / F(0.55)))
    colour = colour + (coat.lit - colour) * coat.ink[:, None]             # ink is the same in light and shade
    tight = glide(open_ / F(CREASE_FROM))[:, None]
    colour = colour * (np.array(CREASE_TINT, np.float32) + (1 - np.array(CREASE_TINT, np.float32)) * tight)
    # The warm light on its edges.
    flat = np.maximum(np.sqrt(right * right + up * up), F(1e-6))
    away = 1 - facing
    seen_ = glide((open_ - F(0.25)) / F(0.35)) * coat.rim * (1 - coat.ink)
    top = glide((up - RIM_TOP[0]) / (RIM_TOP[1] - RIM_TOP[0]))
    warm = RIM[4] * (RIM_TOP[2] + (1 - RIM_TOP[2]) * top) * glide((away - RIM[0] - RIM_TOP[3] * (1 - top)) / (RIM[1] - RIM[0]))
    warm = warm * glide(((right * RIM_WAY[0] + up * RIM_WAY[1]) / flat - RIM[2]) / (RIM[3] - RIM[2])) * seen_
    colour = 1 - (1 - colour) * (1 - RIM_LIGHT * warm[:, None])
    a0, a1, b0, b1, way = RIM_LEFT
    dim = glide((away - a0) / (a1 - a0)) * glide(((right * way[0] + up * way[1]) / flat - b0) / (b1 - b0)) * seen_
    colour = 1 - (1 - colour) * (1 - RIM_LEFT_LIGHT * (dim * coat.left)[:, None])
    # Its very edge, darker.
    return colour * (1 - (1 - OUTLINE[1]) * glide((OUTLINE[0] - facing) / F(0.06) + F(0.5)) * (1 - warm) * (1 - coat.ink))[:, None]


def evened(values, pixel, times):
    """Values worked out for some pixels of the picture, each evened out with those of its
    neighbours that have one, so many times over: what is left of the grain of working
    them out one point to a pixel."""
    sheet = np.zeros((H + 2, W + 2), np.float32)
    have = np.zeros((H + 2, W + 2), np.float32)
    at = (pixel // W + 1, pixel % W + 1)
    sheet[at], have[at] = values, 1.0
    for _ in range(times):
        for axis in (0, 1):
            sheet = sheet * 2 + np.roll(sheet, 1, axis) + np.roll(sheet, -1, axis)
            have = have * 2 + np.roll(have, 1, axis) + np.roll(have, -1, axis)
        keep = have > 0
        sheet[keep] /= have[keep]
        have = keep.astype(np.float32)
    return sheet[at]


def render(pose, ss=None, view=None):
    """One pose as a picture: its colours times how solid each pixel is, and how solid."""
    ss = ss or SS
    view = view or eye()
    sheet = Sheet(X0, Y1, OUT * ss, W * ss, H * ss)
    model = Model(pose)
    rows, cols, (dx, dy, dz), t = meet(model, view, sheet)
    px, py, pz = F(view.at[0]) + dx * t, F(view.at[1]) + dy * t, F(view.at[2]) + dz * t

    # Which way the surface faces there.
    e = F(0.45)
    n = np.zeros((len(px), 3), np.float32)
    for kx, ky, kz in ((1, -1, -1), (-1, -1, 1), (-1, 1, -1), (1, 1, 1)):
        d = model.far(px + e * kx, py + e * ky, pz + e * kz)
        n += d[:, None] * np.array([kx, ky, kz], np.float32)
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-6)
    nx, ny, nz = n[:, 0], n[:, 1], n[:, 2]
    facing = np.clip(-(nx * dx + ny * dy + nz * dz), 0.0, 1.0)      # 1 where it faces us squarely, 0 at its edge
    # The light is fixed to the picture: its direction as we see it, and so in the room.
    light = np.asarray(LIGHT) / np.linalg.norm(LIGHT)
    lx, ly, lz = (F(v) for v in view.across * light[0] + view.above * light[1] - view.ahead * light[2])
    towards = nx * lx + ny * ly + nz * lz

    # How shut away from the light it is, which changes slowly from place to place, is
    # worked out for one point of each pixel of the finished picture and used for all of
    # that pixel's points: the one nearest the pixel's middle.
    pixel = (rows // ss) * W + cols // ss
    off = (rows % ss - (ss - 1) / 2) ** 2 + (cols % ss - (ss - 1) / 2) ** 2
    order = np.lexsort((off, pixel))
    first = order[np.concatenate([[True], pixel[order][1:] != pixel[order][:-1]])]
    which = np.searchsorted(pixel[first], pixel)
    qx, qy, qz, mx, my, mz = px[first], py[first], pz[first], nx[first], ny[first], nz[first]
    # In a crease, or under something: how much nearer something else is than it would
    # be on open ground, a little way out from the surface.
    hollow = np.zeros(len(first), np.float32)
    model.bare = True                                       # its teeth are too small to shut anything in, or to throw a shadow
    for reach, weight in ((2.2, 0.25), (5.0, 0.35), (15.0, 0.5)):
        d = model.far(qx + mx * F(reach), qy + my * F(reach), qz + mz * F(reach))
        hollow += F(weight) * np.clip(1 - d / F(reach), 0.0, 1.0)
    open_ = evened(1 - np.clip(hollow, 0.0, 1.0), pixel[first], 1)[which]
    # In shadow: a line is followed from the point towards the light, and the nearer it
    # passes to anything on the way, the deeper the shadow.
    sun = np.ones(len(first), np.float32)
    lit_ = np.nonzero(towards[first] > TURN[0])[0]
    sx_, sy_, sz_ = qx[lit_] + mx[lit_] * F(1.2), qy[lit_] + my[lit_] * F(1.2), qz[lit_] + mz[lit_] * F(1.2)
    along = np.full(len(lit_), F(5.0))                     # not from right beside it: small things throw no shadow at their feet
    shade_ = np.ones(len(lit_), np.float32)
    before = np.full(len(lit_), F(1e3))
    for _ in range(14):
        d = model.far(sx_ + lx * along, sy_ + ly * along, sz_ + lz * along)
        # How near the line came to anything between this step and the last one: from
        # the two distances, which says more than either does, and leaves no bands.
        d = np.maximum(d, 0.0)
        back = np.minimum(d * d / (2 * np.maximum(before, F(1e-3))), F(0.6) * d)
        near = np.sqrt(np.maximum(d * d - back * back, 0.0))
        shade_ = np.minimum(shade_, F(5.0) * near / np.maximum(along - back, F(1e-3)))
        before = d
        along = along + np.clip(d, 2.0, 16.0)
    model.bare = False
    sun[lit_] = np.clip(shade_, 0.0, 1.0)
    sun = evened(sun, pixel[first], 2)[which]

    coat, deep = paint(model, px, py, pz)
    colour = shade(coat, nx, ny * F(view.above[1]) + nz * F(view.above[2]), facing, towards, open_, F(1 - SHADOW) + F(SHADOW) * glide(sun))
    colour *= deep[:, None]
    flash = model.pose["flash"]
    if flash:
        colour += (1 - colour) * F(flash)

    out = np.zeros((H * ss, W * ss, 4), np.float32)
    out[rows, cols, :3] = np.clip(colour, 0.0, 1.0)
    out[rows, cols, 3] = 1.0
    img = out.reshape(H, ss, W, ss, 4).mean(axis=(1, 3))
    return effects(img, model)


def kinds(pose, view, sheet):
    """What each pixel of a sheet shows, without the light: 0 nothing, 1 fur, 2 cream,
    3 white (eyes, teeth and claws), 4 dark (pupils, the inside of its mouth). Nothing
    here calls this. It is what the model was compared with its pictures by, from each
    picture's own place, when its shape was fitted; the program that did the fitting is
    not kept in the pack, since it is no use without the pictures."""
    model = Model(pose)
    rows, cols, (dx, dy, dz), t = meet(model, view, sheet)
    coat, _ = paint(model, F(view.at[0]) + dx * t, F(view.at[1]) + dy * t, F(view.at[2]) + dz * t)
    names = np.stack([TEAL[0], CREAM[0], WHITE[0], PUPIL_INK, LINE, INSIDE[0], MOUTH[0], SEAM])
    nearest = np.argmin(((coat.lit[:, None, :] - names[None]) ** 2).sum(axis=2), axis=1)
    out = np.zeros((sheet.high, sheet.wide), np.int8)
    out[rows, cols] = np.array([1, 2, 3, 4, 4, 1, 4, 1], np.int8)[nearest]
    return out


def to_image(img):
    a = img[..., 3:]
    rgb_ = np.where(a > 1e-4, img[..., :3] / np.maximum(a, 1e-4), 0)
    return Image.fromarray((np.dstack([np.clip(rgb_, 0, 1), np.clip(a, 0, 1)]) * 255 + 0.5).astype(np.uint8), "RGBA")


# ---------------------------------------------------------------- flat things
# Stars, a glow, dust, a bubble and so on are not solid: they are painted flat, straight on
# to the finished picture, in front of Munchlax or behind it. Where they are is in units
# across and up from the anchor, as `seen` gives them.

def stamp(img, x, y, reach, shade, alpha=1.0, back=False):
    """Paints something on the picture: shade(u, v) gives its colour and how solid it is at
    each point, u units right of its middle and v up."""
    x0, x1 = max(0, int((x - reach - X0) * OUT)), min(W, int((x + reach - X0) * OUT) + 2)
    y0, y1 = max(0, int((Y1 - y - reach) * OUT)), min(H, int((Y1 - y + reach) * OUT) + 2)
    if x0 >= x1 or y0 >= y1 or alpha <= 0.003:
        return
    u = (X0 + (np.arange(x0, x1, dtype=np.float32) + 0.5) / OUT - x)[None, :]
    v = (Y1 - (np.arange(y0, y1, dtype=np.float32) + 0.5) / OUT - y)[:, None]
    colour, cover = shade(u + 0 * v, v + 0 * u)
    cover = np.clip(cover, 0.0, 1.0) * F(alpha)
    piece = np.dstack([np.broadcast_to(colour, cover.shape + (3,)) * cover[..., None], cover])
    part = img[y0:y1, x0:x1]
    part[...] = part + piece * (1 - part[..., 3:]) if back else piece + part * (1 - piece[..., 3:])


def solid(d):
    """How solid a pixel is, from how far inside a shape it is, in units."""
    return np.clip(d * OUT + 0.5, 0.0, 1.0)


def turned(u, v, deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return u * c + v * s, -u * s + v * c


def star_(size, rot=0.0):
    def shade(u, v):
        a, b = turned(u, v, rot)
        r = np.hypot(a, b) / size
        body = solid((1 - ((np.abs(a) / size) ** 0.6 + (np.abs(b) / size) ** 0.6)) * size * 0.45)
        colour = SPARK + (SPARK_LIGHT - SPARK) * np.clip(1.5 - 2.4 * r, 0, 1)[..., None]
        colour = colour + (1 - colour) * np.clip(1 - r / 0.28, 0, 1)[..., None]
        halo = 0.38 * np.exp(-(r / 0.55) ** 2)
        return np.where(body[..., None] > 0.4, colour, SPARK_LIGHT), np.maximum(body, halo)
    return shade


def glow_(size):
    def shade(u, v):
        r = np.hypot(u, v) / size
        colour = SPARK_LIGHT + (1 - SPARK_LIGHT) * np.clip(1 - r / 0.35, 0, 1)[..., None]
        return colour, 0.85 * np.exp(-(r / 0.42) ** 2) * np.clip(1.7 - 1.7 * r, 0, 1)
    return shade


def bubble_(size):
    def shade(u, v):
        r = np.hypot(u, v) / size
        disc = solid((1 - r) * size)
        glint = np.exp(-(((u + 0.4 * size) / (0.2 * size)) ** 2 + ((v - 0.42 * size) / (0.13 * size)) ** 2))
        glint = glint + 0.6 * np.exp(-(((u - 0.45 * size) / (0.1 * size)) ** 2 + ((v + 0.42 * size) / (0.07 * size)) ** 2))
        colour = BUBBLE + (1 - BUBBLE) * np.clip(glint + 0.3 * r ** 5, 0, 1)[..., None]
        return colour, np.maximum(disc * (0.20 + 0.60 * r ** 5), np.clip(glint, 0, 1) * 0.95 * disc)
    return shade


def dust_(size):
    def shade(u, v):
        cover = np.zeros_like(u)
        light = np.zeros_like(u)
        for cx, cy, r in ((0, -0.05, 0.45), (-0.4, -0.16, 0.32), (0.4, -0.14, 0.34), (-0.1, 0.22, 0.32), (0.26, 0.14, 0.27)):
            d = np.hypot(u / size - cx, v / size - cy) / r
            a = np.clip((1 - d) * 3.2, 0, 1)
            light = np.where(a > cover, np.clip(0.6 + 0.5 * (v / size - cy) / r, 0, 1), light)
            cover = np.maximum(cover, a)
        return DUST * (0.74 + 0.26 * light)[..., None], cover * 0.9
    return shade


def pom_(size, rot=0.0):
    def shade(u, v):
        cover = np.zeros_like(u)
        for k in range(8):
            a, b = turned(u, v, rot + 45.0 * k)
            t = np.clip((a - 0.42 * size) / (0.58 * size), 0.02, 0.98)
            wide = (0.15 if k % 2 == 0 else 0.10) * size * np.sin(np.pi * t) ** 0.6
            cover = np.maximum(cover, solid(wide - np.abs(b)) * (a > 0.42 * size) * (a < size))
        r = np.hypot(u, v) / size
        return SPARK + (SPARK_LIGHT - SPARK) * np.clip(1.7 - 1.5 * r, 0, 1)[..., None], cover
    return shade


def crumb_(size, rot=0.0, red=False, tint=None):
    """A bit of apple: of its skin, or of its flesh. Or, with `tint`, a bit of a berry or a
    Poké Block: the name of one of the things in the bowl."""
    colour = {"aguav": AGUAV, "chesto": CHESTO, "heap": HEAP, **BLOCKS}[tint][0] if tint else (RED[0] if red else WHITE[0])

    def shade(u, v):
        a, b = turned(u, v, rot)
        return colour, solid(size - np.hypot(a * 0.85, b * 1.25))
    return shade


def whiff_(size, rot=0.0, wave=0.0):
    """A smell on the air: a pale ribbon that winds, thin at both ends. `wave` is how far
    along its winding it has got, in turns."""
    def shade(u, v):
        a, b = turned(u, v, rot)
        along = np.clip(a / size, -1.0, 1.0)
        mid = 0.24 * size * np.sin(2 * np.pi * (0.75 * along + wave))
        thick = 0.11 * size * (1 - along * along) ** 0.7
        return WHIFF, 0.8 * np.clip((thick - np.abs(b - mid)) * OUT * 0.5 + 0.5, 0.0, 1.0) * (np.abs(a) < size)
    return shade


def pop_(size, open_=0.0):
    """A bubble bursting: its rim as a ring that opens out and breaks into eight pieces,
    each of them shorter the further it has gone."""
    def shade(u, v):
        r = np.hypot(u, v)
        ring = solid(1.7 - np.abs(r - size * (1 + 0.55 * open_)))
        a = (np.arctan2(v, u) / (2 * np.pi) * 8) % 1.0 - 0.5
        piece = solid((0.5 * (1 - 0.7 * open_) - np.abs(a)) * r * (2 * np.pi / 8))
        return BUBBLE + (1 - BUBBLE) * F(0.5), ring * piece
    return shade


FLAT = dict(star=star_, glow=glow_, bubble=bubble_, dust=dust_, pom=pom_, crumb=crumb_, pop=pop_, whiff=whiff_)


def effects(img, model):
    for name, x, y, opts in model.pose["fx"]:
        opts = dict(opts)
        alpha, back, size = opts.pop("alpha", 1.0), opts.pop("back", False), opts.pop("size", 10.0)
        opts.pop("fixed", None)
        if size > 0.2:
            stamp(img, x, y, size * (2.0 if name == "pop" else 1.25) + 2, FLAT[name](size, **opts), alpha, back)
    return img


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
    """How far the lids are down for blinks that start at the times given. A blink lasts a
    quarter of whatever the times are in: seconds, or beats in a dance, where it is an
    eighth of a second."""
    for s in starts:
        u = (t - s) / 0.25
        if 0 <= u < 1:
            return (0.55, 1.0, 1.0, 0.5)[int(u * 4)]
    return 0.0


def lids(upper=0.0, lower=0.0):
    return ((upper, lower), (upper, lower))


OPEN, SHUT, HAPPY = lids(), lids(1, 0), lids(0, 1)
REST = (0.0, 0.0, 0.0, 0.0, 0.0)         # an arm hanging at its side


def arm(raised=0.0, forward=0.0, across=0.0, bent=0.0, rolled=0.0):
    return (raised, forward, across, bent, rolled)


def mix(a, b, k):
    """Part way from one tuple of numbers to another."""
    return tuple(x + (y - x) * k for x, y in zip(a, b))


def where(pose, part, point):
    """Where a point of one of its parts is in a pose: in the room, and on the sheet. That
    is before the springs have swung anything and before the pose is stood on the floor;
    flat things placed by it are moved with the pose when it is stood (see `stood`)."""
    m = Model(pose)
    at = getattr(m, part).at(point)
    return at, seen(at)


def belly(across=0.0, up=0.0):
    """A point on the front of its belly, in its body's own measurements."""
    y = PATCH[1] + up
    deep = float(spline(body_at(), BODY_FRONT)(y))
    wide = float(spline(body_at(), BODY_WIDE)(y))
    return (across, y, deep * math.sqrt(max(0.0, 1 - (across / wide) ** 2)))


REACHES = {}
SPRING_MOST = 2000.0                     # the hardest pull a spring is given, in units a second, a second


def reach(side, target, rolled=0.0, bent=None):
    """How to hold an arm so that its hand is at a point (in the measurements of its body
    above the hips; side is -1 for the arm on our left): found by trying, from a coarse
    net of ways of holding it down to a fine one."""
    key = (side, tuple(round(float(v), 2) for v in target), rolled, bent)
    if key not in REACHES:
        target_ = np.asarray(target, float)

        def miss(a):
            m = Model({"arm_l" if side < 0 else "arm_r": a})
            palm = np.linalg.inv(m.upper.M) @ (m.palms[0 if side < 0 else 1] - m.upper.t)
            return float(np.linalg.norm(palm - target_))
        best = min(((miss(arm(r, f, c, b, rolled)), (r, f, c, b)) for r in range(-30, 150, 30) for f in range(-30, 120, 30)
                    for c in range(0, 100, 25) for b in ((bent,) if bent is not None else (0, 25, 50))), key=lambda v: v[0])
        value, at = best
        step = 15.0
        while step > 0.5:
            moved = False
            for i in range(4 if bent is None else 3):
                for d in (step, -step):
                    trial = list(at)
                    trial[i] += d
                    if i == 3 and not 0 <= trial[3] <= 60:
                        continue
                    v = miss(arm(*trial, rolled))
                    if v < value - 1e-4:
                        value, at, moved = v, tuple(trial), True
            if not moved:
                step *= 0.5
        REACHES[key] = arm(*[round(v, 1) for v in at], rolled)
    return REACHES[key]


def low_points(model):
    """The points of it that could be the lowest thing we see: the tips of its hem, and
    the rest (the edges of its soles, the tips of its claws and its fingertips)."""
    mid, notch = BODY_AT[2], notches()
    hem, rest = [], []
    for k in range(HEM_POINTS):
        a = 2 * math.pi * (k + 0.5) / HEM_POINTS
        low = notch - (notch - HEM_LOW) * HEM_VARY[(k + 1) % HEM_POINTS]       # how low this point's tip is, standing
        reach = math.tan(math.radians(HEM_SPLAY)) * float(below(notch - low, HEM_EASE))
        y = mid - (mid - low) * (1 - 0.5 * model.settle)    # and where it is in its body, squashed as it is
        hang = min(1.2, max(0.0, (notch + 30.0 - y) / (notch + 30.0))) ** 2
        deep = (BODY_FRONT[0] if math.cos(a) > 0 else BODY_BACK[0]) + reach
        hem.append(model.body.at(((BODY_WIDE[0] + reach) * math.sin(a) + float(model.hem[0]) * hang, y, deep * math.cos(a) + float(model.hem[1]) * hang)))
    for foot in model.feet:
        rest += [foot.at((FOOT_R[0] * math.cos(a), 0.0, FOOT_R[2] * math.sin(a))) for a in np.linspace(0, 2 * math.pi, 12, endpoint=False)]
        rest += [foot.at((c, 0.0, CLAW[4] + CLAW[2])) for c in (-CLAW[0], 0.0, CLAW[0])]
    for arm_, bend in zip(model.arms, model.bends):
        rest += [arm_.at((tip[0], -tip[1], tip[2] + float(bend) * max(tip[1] - ELBOW * ARM_LONG, 0.0) ** 2)) for _, tip, _, _ in model.digits[:-1]]
    return hem, rest


def stand(pose):
    """A pose with it stood on the floor of the picture, which is the line the app puts the
    pack's anchor on. Seen from a little above, the lowest thing in the picture is the
    front of its hem, and whenever it bows or rocks that dips or lifts. So the body rides
    up or down over its feet by as much as keeps the lowest point of the hem on the line;
    and when its feet are stuck out in front, as when it sits, the whole of it is lifted
    until the lowest of those is on the line instead. A hop (`y`) is on top of this."""
    view = eye()
    q = dict(pose, y=0.0, ride=0.0)

    def lowest(points):
        return min((view.seen(point) for point in points), key=lambda v: v[1])
    for _ in range(3):
        _, low, deep = lowest(low_points(Model(q))[0])
        q["ride"] -= low * deep / view.far
    for _ in range(3):
        hem, rest = low_points(Model(q))
        _, low, deep = lowest(hem + rest)
        if low > -0.01:
            break
        q["y"] -= low * deep / view.far
    q["ride"], q["y"] = round(q["ride"], 2), round(q["y"], 2) + pose.get("y", 0.0)
    return q


def stood(pose):
    """A pose stood on the floor, and the flat things a clip has placed on it moved with it:
    they were placed before it was stood, so they go by as far as standing it has moved
    its shoulders in the picture. Dust is on the floor, and stays there, and so does
    anything a clip marks as `fixed`: something that belongs to the room, not to Munchlax."""
    q = stand(pose)
    if any(len(thing) > 5 and thing[5] for thing in q.get("things", ())):
        # What it holds was placed in its paws before it was stood, and goes with them.
        by = Model(q).upper.at(NECK) - Model(pose).upper.at(NECK)
        q["things"] = [(thing[0], tuple(np.asarray(thing[1], float) + by)) + tuple(thing[2:]) if len(thing) > 5 and thing[5] else thing
                       for thing in q["things"]]
    if q.get("fx"):
        a, b = seen(Model(pose).upper.at(NECK)), seen(Model(q).upper.at(NECK))
        q["fx"] = [(name, x, y, opts) if name == "dust" or dict(opts).get("fixed") else (name, x + b[0] - a[0], y + b[1] - a[1], opts)
                   for name, x, y, opts in q["fx"]]
    return q


def neat(pose):
    """A pose with its numbers rounded, so that two moments that look the same are the
    same, and the app is given one frame for them, not two."""
    def tidy(v):
        if isinstance(v, (bool, str)):
            return v
        if isinstance(v, (int, float, np.floating, np.integer)):
            return round(float(v), 2)
        if isinstance(v, dict):
            return tuple(sorted((k, tidy(x)) for k, x in v.items()))
        if isinstance(v, (tuple, list, np.ndarray)):
            return tuple(tidy(x) for x in v)
        return v
    out = {}
    for key, value in pose.items():
        value = tidy(value)
        if key == "eyes":
            value = tuple(tuple(round(x * 10) / 10 for x in eye_) for eye_ in value)
        if key == "fx":
            value = tuple((n, x, y, dict(o)) for n, x, y, o in value)
        out[key] = value
    return out


def springs(poses, fps, loop):
    """Adds what trails after it to each pose. Its ears, its arms and the hem of its fur are
    weights on springs, pulled by how its head, its shoulders and its hips are speeding
    up: the ears trail behind a nod or a jerk of the head and splay when it lands, the
    arms float up as it drops and flop when it lands, and the hem swings."""
    n = len(poses)
    if n < 3:
        return poses
    models = [Model(p) for p in poses]

    def pull(points, frames):
        """How each point is speeding up, in its own part's directions: from where it is
        and where it has been, never from where it is going, so nothing stirs before
        what sets it off."""
        points = np.array(points)
        if loop:
            a = (points - 2 * np.roll(points, 1, axis=0) + np.roll(points, 2, axis=0)) * fps * fps
        else:
            a = np.zeros_like(points)
            a[2:] = (points[2:] - 2 * points[1:-1] + points[:-2]) * fps * fps
        out = []
        for acc, f in zip(a, frames):
            axes = f.M / np.maximum(np.linalg.norm(f.M, axis=0, keepdims=True), 1e-9)
            out.append(axes.T @ acc)
        return np.array(out)
    head = pull([m.cap.at((0, HEAD_UP, 0)) for m in models], [m.head for m in models])
    chest = pull([m.upper.at((0, SHOULDER[1], 0)) for m in models], [m.upper for m in models])
    hips = pull([m.body.at(HIP) for m in models], [m.upper for m in models])
    sub = 6
    dt = 1.0 / (fps * sub)

    def run(drive, freq, damp, give, most, least=None):
        # A landing pulls ten times harder than anything else does. Were the spring given
        # all of that it would only be thrown against its stop and stick there, so what
        # drives it is limited; what comes out of it is limited too, but seldom has to be.
        drive = np.clip(drive, -SPRING_MOST, SPRING_MOST)
        w = 2 * math.pi * freq
        x = v = 0.0
        out = np.zeros(n)
        for lap in range(3 if loop else 1):
            for i in range(n):
                for _ in range(sub):
                    v += (-w * w * x - 2 * damp * w * v - give * w * w * drive[i]) * dt
                    x += v * dt
                out[i] = x
        return np.clip(out, -most if least is None else least, most)
    # The ears may splay a good way, but come together only a little, or they close up into one.
    ear_x, ear_y, ear_z = run(head[:, 0], 3.2, 0.26, 0.0036, 18), run(head[:, 1], 3.6, 0.30, 0.0022, 6, -12), run(head[:, 2], 3.2, 0.26, 0.0036, 18)
    arm_y, arm_z = run(chest[:, 1], 2.6, 0.30, 0.0036, 22), run(chest[:, 2], 2.4, 0.30, 0.0030, 16)
    hem_x, hem_z = run(hips[:, 0], 2.2, 0.24, 0.0048, 22), run(hips[:, 2], 2.2, 0.24, 0.0048, 22)
    done = []
    for i, p in enumerate(poses):
        still = p.get("still", 0.0)
        q = dict(p)
        q.pop("still", None)

        def snap(v, by=0.5):
            v = round(v * (1 - still) / by) * by
            return 0.0 if abs(v) < 2 * by else v
        (lo, lb), (ro, rb) = p.get("ears", ((0.0, 0.0), (0.0, 0.0)))
        q["ears"] = ((lo - snap(ear_x[i]) - snap(ear_y[i]), lb - snap(ear_z[i])), (ro + snap(ear_x[i]) - snap(ear_y[i]), rb - snap(ear_z[i])))
        for key in ("arm_l", "arm_r"):
            a = p.get(key, REST)
            free = 1 - min(1.0, (abs(a[1]) + abs(a[2])) / 60.0)        # an arm that is doing something is not left to swing
            q[key] = (a[0] + snap(arm_y[i]) * free, a[1] - snap(arm_z[i]) * free) + tuple(a[2:])
        h = p.get("hem", (0.0, 0.0))
        q["hem"] = (h[0] + snap(hem_x[i]), h[1] + snap(hem_z[i]))
        done.append(q)
    return done


# ---------------------------------------------------------------- the clips
#
# Each is given the time in seconds and returns a pose: only what differs from BASE, which
# lists every setting. "Left" and "right" are as we see them when it faces us.

FACING = 20.0                            # how far round to our right it stands when it is doing nothing
IDLE_TALL = 321.0                        # how tall the idle clip comes out, in units: the app walks it 0.55 of this a second
HOLDING = arm(2, 57, 50, 20, -130)       # an arm held out in front with its hand flat, palm up
BUBBLE_AT = (-0.62, -0.30)               # where the middle of a bubble is from the corner of its mouth, as shares of the bubble's size


def on_belly(side, lifted=0.0):
    """An arm with its hand flat on its belly, or lifted off it by so much (0 to 1)."""
    x, y, z = belly(side * 38.0, -13.0 + 10.0 * lifted)
    return reach(side, (x + side * 8.0 * lifted, y, z + 4.0 + 22.0 * lifted), bent=20.0)


# A foot stuck out in front as it sits, its sole towards us: clear of its hem, with its
# heel level with the tips of the hem, which in the picture is the floor it sits on.
SOLES = (2.0, 46.0, 112.0, 68.0, 0.0)


def on_heel(side, toes, splay):
    """A foot stuck out in front as in SOLES, with its toes tipped up and turned out this
    far instead: it turns about its heel, which stays where it is, as a foot resting on its
    heel does. Turned about its middle, its heel would dip, and the whole of Munchlax would
    be lifted to keep it on the floor."""
    def heel(toes_, splay_):
        return ry(side * (FOOT_OUT + splay_)) @ rx(-toes_) @ np.array([0.0, 0.0, -FOOT_R[2]])
    d = heel(SOLES[3], SOLES[4]) - heel(toes, splay)
    return (SOLES[0] + side * d[0], SOLES[1] + d[1], SOLES[2] + d[2], toes, splay)


def sitting():
    """Sat down: the lower half of its body squashes to half its height and the rest of it
    comes down by as much, so its hem is where it was; its feet stick out in front."""
    return dict(yaw=FACING, crouch=0.5 * (BODY_AT[2] - HEM_LOW), foot_l=SOLES, foot_r=SOLES, arm_l=arm(-6, -4, 0, 8), arm_r=arm(-6, -4, 0, 8))


def beat_(u):
    """A thump on the beat that is not a jolt: up quickly, away slowly. u is how far through
    the beat, 0 to 1."""
    u = u % 1.0
    return glide(u / 0.14) if u < 0.14 else math.exp(-4.6 * (u - 0.14))


def idle(t):
    """Standing about, which the app breathes for it. Something to one side catches its
    eye; its tummy rumbles and it gives it a pat; it has a great yawn, smacks its lips and
    shifts its weight from one foot to the other. The app starts this clip again each time
    the mate comes back to standing, and it seldom stands for more than seven seconds, so
    the quiet things come first and the yawn is a treat."""
    p = dict(yaw=FACING)
    up = blink(t, 1.2, 4.21)
    look, nod, turn_, tilt = [0.0, 0.0], 0.0, 0.0, 0.0

    # Its eyes go first, then its head follows them round, and its shoulders a little.
    eyes, head = hold(t, 1.7, 3.75, 0.16), hold(t, 1.85, 4.0, 0.5)
    look[0] -= 5.0 * eyes * (1 - 0.8 * head)
    look[1] += 2.2 * hold(t, 2.7, 3.3, 0.16)
    turn_ -= 36 * head
    tilt -= 5 * head
    p.update(twist=-8 * hold(t, 1.95, 4.05, 0.6), sway=-1.5 * head)
    up = max(up, blink(t, 1.87))

    u = t - 4.5                          # its tummy rumbles
    if 0 <= u < 2.6:
        # The rumble and the pats go three times a second, a whole number of the frames
        # the clip is sampled at, so each shake and each pat is drawn the same.
        rumble = -math.sin(2 * math.pi * 3 * u) * hold(u, 0.0, 0.75, 0.12)
        down, pat = hold(u, 0.12, 2.3, 0.32), hold(u, 0.85, 2.3, 0.3)
        taps = min(1.0, max(0.0, 1.6 * math.sin(2 * math.pi * 3 * (u - 1.125)))) * hold(u, 1.05, 2.1, 0.1)
        nod += 15 * down
        look[1] -= 3.5 * down * (1 - pat)
        tilt += 4 * pat
        p.update(plump=0.07 * rumble + 0.03 * taps, x=0.8 * rumble, bow=3 * down,
                 arm_l=mix(REST, mix(on_belly(-1, 1.0), on_belly(-1), taps), pat))
        if pat > 0.55:
            p["eyes"] = HAPPY

    u = t - 7.15                         # a yawn
    if 0 <= u < 2.85:
        wide = ramp(u, 0.05, 0.8) * (1 - ramp(u, 1.5, 0.5))
        out = ramp(u, 0.2, 0.75) * (1 - ramp(u, 1.5, 0.7))
        smack = bump(u, 2.12, 0.22) + bump(u, 2.44, 0.22)
        nod -= 9 * wide - 3 * smack
        tilt += 5 * wide
        up = max(up, ramp(u, 0.1, 0.4) * (1 - ramp(u, 1.7, 0.4)), 0.35 * hold(u, 1.9, 2.8, 0.25))
        p.update(mouth=0.95 * wide + 0.14 * smack, squash=-0.04 * out, arm_l=arm(40 * out, -14 * out, 0, 8 * out),
                 arm_r=arm(50 * out, -14 * out, 0, 5 * out), twist=5 * out, ears=((6 * wide, 0), (6 * wide, 0)))

    shift = hold(t, 9.1, 9.95, 0.4)      # it shifts its weight
    p["sway"] = p.get("sway", 0.0) + 2.5 * shift
    p["foot_l"] = (0, 3.5 * bump(t, 9.15, 0.5), 0, 6 * bump(t, 9.15, 0.5), 0)
    p.setdefault("ears", ((0.0, 0.0), (-12 * bump(t, 0.5, 0.2) - 8 * bump(t, 0.74, 0.2), 0.0)))
    p.setdefault("eyes", lids(min(1.0, up)))
    p.update(look=tuple(look), head_nod=nod, head_yaw=turn_, head_tilt=tilt)
    return p


def walk(t):
    """One stride (two steps) of a waddle, turned to go to our right. With a walk clip the
    app adds no motion of its own, so all of it is here. Each foot stays where it is put
    on the floor while it carries Munchlax over it, going back exactly as fast as the app
    moves the mate forward, and is then picked up and swung through, already going back
    again as it comes down. Its body rocks over the foot that is down, its head stays more
    upright than the rest of it, and its arms swing against its feet."""
    period, yaw = 0.64, 62.0
    c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
    # The app moves the mate 0.55 of the idle clip's height a second, so that is how fast
    # the floor of the picture goes back under it, and how long a stride is in the picture.
    stride = 0.55 * IDLE_TALL * period / 2
    p = dict(yaw=yaw, head_yaw=-16.0, look=(2.2, 0.0))
    for key, side, start in (("foot_l", -1, 0.0), ("foot_r", 1, 0.5)):
        # The nearer foot looks larger than the farther one, and what it does looks larger
        # too: so that both go back at the floor's speed in the picture, the nearer one
        # takes shorter strides in the room than the farther one.
        mine = stride * eye().flat((0.0, 0.0, FOOT[2] * c - side * FOOT[0] * s))[2] / eye().far
        u = (t / period + start) % 1.0
        if u < 0.5:                      # down, and going back: a whole stride in half the time
            along, up, toes = mine * (0.5 - 2 * u), 0.0, 0.0
        else:                            # picked up, swung through, and going back again as it comes down
            v = (u - 0.5) / 0.5
            along = mine * (-4 * v ** 3 + 6 * v * v - v - 0.5)
            up, toes = 13 * math.sin(math.pi * v) ** 1.2, 22 * math.sin(math.pi * v) * (1 - 1.6 * v)
        p[key] = (side * along * c, up, along * s, toes, -FOOT_OUT)       # its toes point the way it faces as it goes
    ph = 2 * math.pi * t / period
    over = -math.sin(ph + 0.5)           # which foot its weight is over: -1 the left, which is down first, 1 the right
    landed = (2 * t / period) % 1.0      # how long it is since a foot came down, as a share of a step
    # It gives as each foot comes down, and rises over the foot as it passes over it; its
    # hem brushes the floor all the while. Each arm swings against the foot on its own side.
    p.update(rock=3.2 * over, crouch=2.5 * math.exp(-7 * landed) - 3.5 * abs(math.sin(ph)) ** 1.3, plump=0.03 * math.exp(-7 * landed),
             twist=7 * math.cos(ph), head_tilt=-2.5 * over, head_nod=1.5 * math.cos(2 * ph), bow=3.0,
             arm_l=arm(4 + 5 * max(0, -over), -32 * math.cos(ph), 0, 6), arm_r=arm(4 + 5 * max(0, over), 32 * math.cos(ph), 0, 6))
    return p


def sit(t):
    """Sat down with its feet out in front of it, soles towards us. It blinks, wiggles its
    toes, looks about, and gives a contented sigh."""
    p = dict(sitting(), eyes=lids(blink(t, 1.2, 3.87, 8.55)))
    wig = hold(t, 2.0, 3.5, 0.25)
    a, b = math.sin(2 * math.pi * 2.0 * t), math.sin(2 * math.pi * 2.0 * t + 2.2)
    p["foot_l"] = on_heel(-1, SOLES[3] + 7 * a * wig, SOLES[4] + 6 * a * wig)
    p["foot_r"] = on_heel(1, SOLES[3] + 7 * b * wig, SOLES[4] + 6 * b * wig)
    eyes, head = hold(t, 4.3, 6.3, 0.16), hold(t, 4.45, 6.5, 0.5)
    p.update(look=(4.5 * eyes * (1 - 0.8 * head), -3 * wig), head_yaw=30 * head, head_tilt=4 * head, head_nod=7 * wig)
    sigh = hold(t, 6.9, 8.2, 0.4)
    if sigh > 0:
        p.update(breath=1.6 * bump(t, 6.9, 0.8), plump=0.04 * ramp(t, 7.4, 0.5) * sigh, head_tilt=5 * sigh, head_nod=4 * sigh,
                 mouth=0.12 * bump(t, 7.3, 0.7), eyes=HAPPY if sigh > 0.5 else lids(0, 0.3))
    return p


def sleep(t):
    """Asleep sitting up, slumped, its head sunk to one side and its ears gone soft. Its
    belly goes out and in as it breathes, its mouth a little open, with a bubble at the
    corner of it that grows as it breathes out. An ear twitches as it dreams. The app adds
    the Zs."""
    b = 0.5 + 0.5 * math.cos(2 * math.pi * t / 4.0)             # 0 breathed out, 1 breathed in, which is how the nap begins
    p = dict(sitting(), eyes=SHUT, bow=7.0 - 2.5 * b, head_nod=14.0 - 4 * b, head_tilt=9.0, head_yaw=-6.0, breath=2.4 * b, plump=0.03 * (1 - b),
             mouth=0.10 + 0.07 * (1 - b), arm_l=arm(-8 + 3 * b, -2, 0, 10), arm_r=arm(-8 + 3 * b, -2, 0, 10), still=1.0,
             foot_l=on_heel(-1, 60.0, 14.0), foot_r=on_heel(1, 56 + 10 * bump(t, 2.5, 0.3), 14.0),
             ears=((12.0 + 2 * b, 6.0), (14.0 + 2 * b - 12 * bump(t, 1.2, 0.22) - 7 * bump(t, 1.46, 0.2), 6.0)))
    _, (x, y, _) = where(p, "jaw", (-0.5 * HEAD_RX, MOUTH_Y + 3, 0.62 * HEAD_FRONT))
    size = 4.5 + 10.0 * (1 - b)
    p["fx"] = [("bubble", x + BUBBLE_AT[0] * size, y + BUBBLE_AT[1] * size, dict(size=size))]
    return p


def bop(t):
    """What it does during the built-in dance moves, which add their own bounces, leans and
    spins: two beats. It dips on each beat and turns its shoulders one way and then the
    other, its arms flapping, its head rocking the other way to its shoulders."""
    b = t / 0.5
    hit = beat_(b)
    side = 1 if int(b) % 2 == 0 else -1
    swing = side * (0.25 + 0.75 * hit)
    return dict(yaw=FACING - 8, crouch=6 * hit, squash=0.025 * hit, twist=11 * swing, head_yaw=-7 * swing, head_tilt=6 * swing, head_nod=5 * hit - 2,
                arm_l=arm(22 + 30 * hit * (side > 0), 10, 0, 8), arm_r=arm(22 + 30 * hit * (side < 0), 10, 0, 8),
                eyes=HAPPY if side > 0 else OPEN, mouth=(0.34 if side > 0 else 0.12) * (0.35 + 0.65 * hit), look=(0, 0) if side > 0 else (3 * hit, 1))


def belly_drum(t):
    """Eight beats. It drums on its belly, one hand and then the other, the belly wobbling
    from each smack; the drumming doubles into a roll; then both hands come down at once,
    it crouches, and jumps for joy in a burst of stars, and lands in a puff of dust. Clip
    dances get no motion from the app, so the bounces and the jump are drawn in."""
    b = t / 0.5
    # When each paw lands, in beats. In the roll the paw on our right comes two frames after
    # the one on our left, so that every smack falls on a frame.
    hits = [(0.5 * k, "lr"[k % 2]) for k in range(1, 8)] + [(4 + 0.5 * k, "l") for k in range(4)] + [(4.2 + 0.5 * k, "r") for k in range(4)]
    hits += [(6.0, "l"), (6.0, "r")]
    front = ramp(b, 0.0, 0.45) * (1 - ramp(b, 6.08, 0.25))     # how far its arms are brought round to its belly
    roll = hold(b, 4.0, 6.0, 0.3)
    pulse = beat_(b) if b < 6 else 0.0
    side = 1 if int(b) % 2 == 0 else -1
    on = ramp(b, 0.0, 0.5) * (1 - ramp(b, 7.5, 0.5))         # it starts and ends standing as it does in the idle clip
    p = dict(yaw=FACING + (10.0 - FACING) * on, eyes=HAPPY if b > 0.25 else OPEN, crouch=4 * pulse + 3 * roll,
             twist=4 * side * (0.3 + 0.7 * pulse) * (1 - roll) * on, head_nod=4 * pulse + 3 * roll, head_tilt=4 * side * (0.3 + 0.7 * pulse) * (1 - roll) * on,
             mouth=(0.22 + 0.22 * pulse + 0.22 * roll) * ramp(b, 0.0, 0.4), x=1.4 * roll * math.sin(2 * math.pi * 8 * t))
    wobble, fx = 0.0, []
    for key, way in (("l", -1), ("r", 1)):
        mine = [h for h, s in hits if s == key]
        before = max([h for h in mine if h <= b], default=None)
        after = min([h for h in mine if h > b], default=None)
        up = 0.0                         # how far the hand is off the belly
        if after is not None:
            start = before if before is not None else after - 1.0
            u = (b - start) / (after - start)
            up = math.sin(math.pi * min(1.0, u)) ** 0.7
        elif before is not None:
            up = min(1.0, (b - before) * 3)
        p["arm_" + key] = mix(REST, mix(on_belly(way), on_belly(way, 1.0), up), front)
        for h in mine:
            age = (b - h) * 0.5
            if age >= 0:
                # A wobble slow enough for the frames to show: out, back past where it was, and still.
                strong = 0.6 if h == 6.0 else (0.55 if h < 4 else 0.4)
                wobble += strong * math.exp(-5 * age) * math.cos(2 * math.pi * 3.2 * age)
                if age < 0.13:
                    _, (x, y, _) = where(p, "body", belly(way * 36.0, -8.0))
                    k = age / 0.13
                    fx.append(("pom", x, y, dict(size=(11 + 12 * k) * (1.35 if h == 6.0 else 1), alpha=1 - k * k, rot=30.0 * (key == "l") + 22.0 * h)))
    p["plump"] = 0.10 * wobble
    if b >= 6.0:
        # Down, up, over the top, and down again.
        leap0, land = 6.28, 7.2
        u = (b - leap0) / (land - leap0)
        air = math.sin(math.pi * u) if 0 <= u <= 1 else 0.0
        thud = kick(b, land, 5.0) if b >= land else 0.0
        up = ramp(b, leap0 - 0.1, 0.3) * (1 - ramp(b, land, 0.6))
        p.update(crouch=13 * bump(b, 5.95, 0.5) + 14 * thud * math.cos(2 * math.pi * 1.5 * (b - land)),
                 squash=0.07 * bump(b, 5.95, 0.5) - 0.06 * air + 0.09 * thud,
                 y=78 * air, twist=0.0, head_tilt=0.0, x=0.0, head_nod=-8 * up + 8 * thud, mouth=0.25 * (1 - ramp(b, 7.5, 0.4)) + 0.6 * up,
                 plump=p["plump"] + (0.08 * math.exp(-10 * (b - land)) * math.cos(2 * math.pi * 1.6 * (b - land)) if b >= land else 0.0),
                 arm_l=mix(p["arm_l"], arm(104, -6, 0, 0), up), arm_r=mix(p["arm_r"], arm(96, -6, 0, 0), up),
                 foot_l=(2 * air, 0, 0, -22 * air, 8 * air), foot_r=(2 * air, 0, 0, -22 * air, 8 * air))
        if b > 7.7:
            p["eyes"] = lids(blink(b, 7.72))
        if 0 <= u < 1.3:
            _, (cx, cy, _) = where(p, "cap", (0, 0.5 * HEAD_UP, 0))
            for k in range(9):
                rnd = random.Random(40 + k)
                a = 2 * math.pi * k / 9 + 0.3
                far = (80 + 85 * min(1.0, u * 1.1) ** 0.6) * rnd.uniform(0.8, 1.15)
                fx.append(("star", cx + far * math.cos(a) * 1.05, cy + far * math.sin(a) * 0.8 - 30 * u * u,
                           dict(size=rnd.uniform(9, 16) * (1 - 0.45 * u), alpha=min(1.0, 2.6 * (1.3 - u)), rot=40.0 * u + 20 * k, back=k % 3 == 0)))
        if 0 <= b - land < 0.55:
            k = (b - land) / 0.55
            for way in (-1, 1):
                fx.append(("dust", way * (BODY_WIDE[0] + 34 + 40 * k), 2 + 8 * k, dict(size=16 + 16 * k, alpha=0.9 * (1 - k))))
    p["fx"] = fx
    return p


def metronome(t):
    """Eight beats. Both arms up, and the whole of it rocks from side to side, tick, tock:
    its weight goes over one foot and the other comes off the floor, its head lagging a
    little behind its shoulders and its eyes going ahead of them, while a light gathers at
    each hand. Then it spins right round with a hop and the light goes off in a ring of
    stars."""
    b = t / 0.5
    go = 6.0
    up = ramp(b, 0.0, 0.8) * (1 - ramp(b, 7.25, 0.6))

    def tick(b):
        """Which side it is over, -1 to 1. Each beat it swings across in under half a beat,
        gently at first, goes a little past and rocks back; and it comes upright as it
        crouches for the hop."""
        if b < 1:
            return 0.0
        if b >= go - 0.3:
            return (1.0 if int(go - 1.001) % 2 == 0 else -1.0) * (1 - float(glide((b - go + 0.3) / 0.45)))
        k = int(b - 1)
        new = 1.0 if k % 2 == 0 else -1.0
        old = 0.0 if k == 0 else -new
        return old + (new - old) * float(glide((b - 1 - k) / 0.45)) + new * 0.15 * settle(b, k + 1.45, 2.0, 4.0)
    s, late = tick(b), tick(b - 0.12)
    u = (b - go - 0.15) / 1.05
    air = math.sin(math.pi * u) if 0 <= u <= 1 else 0.0
    spin = 360 * glide((b - go - 0.1) / 1.2) if b >= go else 0.0
    thud = kick(b, go + 1.2, 5.5) if b >= go + 1.2 else 0.0
    throw = hold(b, go, 7.3, 0.3) if b >= go else 0.0
    on = ramp(b, 0.0, 0.6) * (1 - ramp(b, 7.4, 0.6))         # it starts and ends standing as it does in the idle clip
    # Its weight comes down on the foot it rocks on to, and it gives a little under it.
    beat = (b - 1) % 1.0
    dip = float(glide(beat / 0.42)) * math.exp(-4 * max(0.0, beat - 0.42)) * up if 1 <= b < go - 0.3 else 0.0
    face = hold(b, go, 7.8, 0.35) if b >= go else 0.0      # its joy at the burst, which lasts until it has landed
    p = dict(yaw=FACING + (8.0 - FACING) * on + spin, rock=10.0 * s * up, head_tilt=6.5 * late * up, twist=-4 * s * up,
             look=(4.0 * s * up * (1 - throw), 1.5 * up),
             arm_l=arm(92 * up + 9 * s * up + 14 * throw, -4 * up, 0, 0), arm_r=arm(92 * up - 9 * s * up + 14 * throw, -4 * up, 0, 0),
             foot_l=(0, 7 * max(0.0, s) * up, 0, 10 * max(0.0, s) * up - 20 * air, 0),
             foot_r=(0, 7 * max(0.0, -s) * up, 0, 10 * max(0.0, -s) * up - 20 * air, 0),
             y=52 * air, crouch=3.5 * dip + 9 * bump(b, go - 0.3, 0.5) + 10 * thud * math.cos(2 * math.pi * 1.4 * (b - go - 1.2)),
             squash=0.02 * dip + 0.05 * bump(b, go - 0.3, 0.5) - 0.05 * air + 0.08 * thud,
             hem=(6 * (tick(b - 0.3) - s) * up, 0.0),      # the hem of its fur trails behind each swing
             mouth=max(0.16 * up * (1 - ramp(b, go, 0.3)), 0.8 * face), head_nod=-6 * throw, eyes=HAPPY if face > 0.5 else lids(blink(b, 7.6)),
             flash=0.5 * kick(b, go + 0.15, 9.0) if b >= go + 0.15 else 0.0)
    fx = []
    charge = min(1.0, max(0.0, (b - 0.8) / 5.0))
    m = Model(p)
    tips = [seen(a.at((0, -ARM_LONG - 4, 0))) for a in m.arms]
    if 0.8 < b < go + 0.3:
        fade = 1 - ramp(b, go + 0.05, 0.25)
        for k, (x, y, z) in enumerate(tips):
            fx.append(("glow", x, y + 4, dict(size=(16 + 26 * charge) * (1 + 0.08 * math.sin(2 * math.pi * 3 * t + k)), alpha=fade, back=True)))
            fx.append(("star", x, y + 4, dict(size=8 + 11 * charge, rot=150.0 * t + 45 * k, alpha=fade)))
            for j in range(2):           # a twinkle or two left behind where the hand has been
                age = (t * 5 + 0.5 * j + 0.3 * k) % 1.0
                rnd = random.Random(int(t * 5 + 0.5 * j + 0.3 * k) * 7 + j + 3 * k)
                fx.append(("star", x - 18 * s * age + rnd.uniform(-22, 22), y + 6 - 50 * age + rnd.uniform(-12, 12),
                           dict(size=6.5 * (1 - age) * (0.5 + charge), rot=rnd.uniform(0, 90), alpha=fade * (1 - age))))
    burst = (b - go - 0.15) / 1.5
    if 0 <= burst < 1:
        cx, cy, _ = seen(m.cap.at((0, HEAD_UP, 0)))
        fx.append(("glow", cx, cy, dict(size=36 + 84 * (1 - burst), alpha=(1 - burst) ** 2, back=True)))
        for k in range(12):
            rnd = random.Random(900 + k)
            a = 2 * math.pi * k / 12 + 0.2
            far = (45 + 115 * burst ** 0.55) * rnd.uniform(0.75, 1.1)
            fx.append(("star", cx + far * math.cos(a) * 1.2, cy + far * math.sin(a) * 0.7 - 50 * burst * burst,
                       dict(size=rnd.uniform(10, 18) * (1 - 0.5 * burst), rot=rnd.uniform(0, 90) + 120 * burst,
                            alpha=min(1.0, 3 * (1 - burst)), back=k % 3 == 0)))
    p["fx"] = fx
    return p


APPLE = 15.0                             # how big the apple is: half as wide


def apple_toss(t):
    """Eight beats. It brings an apple out from behind its back, tosses it from hand to
    hand over its head, its head and eyes following it all the way, then throws it high,
    tips its head back with its mouth as wide as it goes, and catches it: a chomp, a
    munch, crumbs, and a gulp."""
    b = t / 0.5
    flights = [(1.2, 2.5, "l", "r"), (3.0, 4.3, "r", "l"), (4.9, 6.5, "l", "m")]       # leaves a hand, lands, from, to
    p = dict(yaw=FACING + (10.0 - FACING) * ramp(b, 0.0, 0.5) * (1 - ramp(b, 7.5, 0.5)))     # it starts and ends standing as it does in the idle clip
    fetch = bump(b, 0.0, 0.9) if b < 0.45 else (1 - ramp(b, 0.45, 0.55))      # its hand goes behind its back for it
    busy = {"l": ramp(b, 0.5, 0.5) * (1 - ramp(b, 5.3, 0.7)), "r": ramp(b, 1.4, 0.6) * (1 - ramp(b, 3.5, 0.7))}
    for key in ("l", "r"):
        a = mix(REST, HOLDING, busy[key])
        throw = sum(-0.5 * bump(b, s - 0.42, 0.42) + 1.0 * bump(b, s - 0.12, 0.5) for s, e, src, dst in flights if src == key)
        give = sum(bump(b, e - 0.05, 0.5) for s, e, src, dst in flights if dst == key)
        p["arm_" + key] = (a[0] + 25 * throw, a[1] + 55 * throw - 12 * give, a[2], a[3] - 14 * throw + 10 * give, a[4])
    if b < 1.0:
        p["arm_l"] = mix(p["arm_l"], arm(6, -58, 0, 10), fetch)
        p["twist"] = -9 * fetch
    gape = hold(b, 5.6, 6.74, 0.22)
    chew = b - 6.62
    # The whole of it takes part: it sinks as it winds up for a throw, rises with it, gives
    # under a catch and rocks towards the paw that makes it, and leans back to wait, mouth
    # wide, for the last one.
    wind = sum(bump(b, s - 0.42, 0.42) for s, e, src, dst in flights)
    rise = sum(bump(b, s - 0.12, 0.5) for s, e, src, dst in flights)
    catch = sum((-1 if dst == "l" else 1) * bump(b, e - 0.05, 0.5) for s, e, src, dst in flights if dst != "m")
    p.update(mouth=0.98 * gape, head_nod=-24 * gape, squash=0.02 * wind - 0.02 * rise - 0.02 * gape, bow=-4 * gape,
             crouch=6 * wind - 3 * rise + 4 * abs(catch), rock=2.5 * catch)

    def hand(key, pose):
        m = Model(pose)
        i = 0 if key == "l" else 1
        return m.palms[i] + m.palm_ways[i] * (APPLE + 1.0)
    apple = None
    for s, e, src, dst in flights:
        if s <= b < e:
            u = (b - s) / (e - s)
            a0 = hand(src, p)
            if dst == "m":               # in at its mouth: it comes down in front of its face, to the gap between its lips
                lips = [where(p, part, (0, MOUTH_Y, 0.97 * HEAD_FRONT))[0] for part in ("cap", "jaw")]
                a1 = 0.5 * (lips[0] + lips[1]) + np.array([0.0, 0.0, APPLE + 6.0])
            else:
                a1 = hand(dst, p)
            at = a0 + (a1 - a0) * u
            at[1] += (230.0 if dst == "m" else 200.0) * 4 * u * (1 - u) * (1 - 0.25 * u if dst == "m" else 1.0)
            apple = (at, 300 * u * (1 if dst == "r" else -1) * (1.6 if dst == "m" else 1))
    if apple is None and b < flights[-1][0]:
        key = "l"
        for s, e, src, dst in flights:
            if b >= e and dst in "lr":
                key = dst
        apple = (hand(key, p), 0.0)
    elif apple is None and b < 6.62:     # caught: it lies on its tongue until its mouth shuts on it
        apple = (where(p, "jaw", (0, MOUTH_Y + 14, 0.78 * HEAD_FRONT))[0], 0.0)
    if apple is not None and b >= 0.42:
        at, roll = apple
        x, y, _ = seen(at)
        hx, hy, _ = seen(where(p, "cap", (0, 10, 0.8 * HEAD_FRONT))[0])
        dx, dy = x - hx, y - hy
        far = math.hypot(dx, dy) + 1e-6
        k = min(1.0, far / 160)
        p["look"] = (5.0 * dx / far * k, 4.0 * dy / far * k)
        p["head_yaw"] = 20 * dx / far * k
        p["head_nod"] = p["head_nod"] - 13 * max(0.0, dy / far) * k * (1 - gape)
        p["head_tilt"] = 4 * dx / far * k
        p["things"] = [("apple", tuple(at), APPLE, 20.0, roll)]
    if chew >= 0:
        # A chomp, its cheeks full and its jaw going, and a gulp that goes down into its belly.
        munch = max(0.0, math.sin(2 * math.pi * 2.2 * (chew - 0.08))) * (0.08 < chew < 0.78)
        gulp = bump(chew, 0.78, 0.3)
        p.update(mouth=0.2 * munch, head_squash=0.07 * kick(chew, 0.0, 9.0) + 0.03 * munch, head_nod=5 * munch + 9 * gulp - 4 * bump(chew, 0.6, 0.25),
                 crouch=2 * munch,
                 eyes=HAPPY, plump=0.05 * bump(chew, 0.9, 0.3), breath=1.5 * bump(chew, 0.85, 0.35), look=(0.0, 0.0), head_yaw=0.0,
                 head_tilt=3 * math.sin(2 * math.pi * 2.2 * chew) * (chew < 0.78))
        fx = []
        _, (mx, my, _) = where(p, "jaw", (0, MOUTH_Y, 0.9 * HEAD_FRONT))
        for k in range(5):
            rnd = random.Random(60 + k)
            age = chew / 0.7
            if 0.03 < age < 1:
                fx.append(("crumb", mx + rnd.uniform(-70, 70) * age ** 0.6, my + rnd.uniform(10, 45) * age - 130 * age * age,
                           dict(size=rnd.uniform(3.5, 5.5), rot=rnd.uniform(0, 180) + 300 * age, alpha=1 - age ** 3, red=k % 2 == 0)))
        p["fx"] = fx
        if chew > 1.08:
            p["eyes"] = lids(blink(chew, 1.1))
    return p


def nod_off(t):
    """An action, seven and a half seconds. It yawns, its eyelids sink, its head nods lower
    each time and it goes to sleep where it stands, tipping slowly over with a bubble
    growing at its mouth. The bubble bursts; it starts awake with a hop, shakes its head,
    and grins. It starts and ends standing as in the idle clip."""
    wake = 4.75
    p = dict(yaw=FACING)
    corner = (-0.52 * HEAD_RX, MOUTH_Y + 3, 0.6 * HEAD_FRONT)      # the corner of its mouth, where the bubble grows
    if t < 1.6:
        wide = ramp(t, 0.1, 0.65) * (1 - ramp(t, 1.15, 0.45))
        out = hold(t, 0.2, 1.55, 0.5)
        p.update(mouth=0.92 * wide, head_nod=-12 * wide, squash=-0.03 * wide,
                 arm_l=arm(48 * out, -8 * out, 0, 8 * out), arm_r=arm(56 * out, -8 * out, 0, 5 * out),
                 eyes=lids(max(ramp(t, 0.15, 0.35) * (1 - ramp(t, 1.3, 0.3)), 0.25 * ramp(t, 1.3, 0.3))))
    elif t < wake:
        # Dropping off: each nod goes lower and its lids come back up less.
        u = t - 1.6
        nod = (0.5 - 0.5 * math.cos(2 * math.pi * u / 0.9)) if u < 1.8 else 0.0
        deep, asleep = ramp(u, 0.0, 1.8), ramp(u, 1.7, 0.4)
        breath = (0.5 - 0.5 * math.cos(2 * math.pi * (u - 1.9) / 1.3)) if u > 1.9 else 0.0
        over = ramp(u, 1.9, 1.25) ** 2
        p.update(eyes=lids(min(1.0, 0.25 + 0.5 * deep + 0.45 * nod * (1 - asleep) + asleep)),
                 head_nod=4 * deep + 15 * nod * (0.5 + 0.5 * deep) * (1 - asleep) + 14 * asleep + 2 * breath,
                 head_tilt=6 * asleep + 2 * math.sin(2 * math.pi * u / 2.4) * (1 - asleep),
                 sway=1.6 * math.sin(2 * math.pi * u / 2.6) * (1 - asleep) + 7.0 * over, bow=2 * deep + 3 * asleep, breath=1.4 * breath,
                 mouth=0.12 * asleep + 0.05 * breath, arm_l=arm(-2 * asleep, 5 * asleep), arm_r=arm(-2 * asleep, 5 * asleep),
                 ears=((5 * asleep, 3 * asleep), (5 * asleep, 3 * asleep)))
        if asleep > 0.5:
            _, (x, y, _) = where(p, "jaw", corner)
            size = 4.0 + 13.0 * ramp(u, 2.0, 1.1) * (1 + 0.04 * math.sin(2 * math.pi * 3 * u))
            burst = (t - wake + 0.15) / 0.2                 # it bursts on its sleeping face, just before it starts awake
            if burst <= 0:
                p["fx"] = [("bubble", x + BUBBLE_AT[0] * size, y + BUBBLE_AT[1] * size, dict(size=size))]
            else:
                p["fx"] = [("pop", x + BUBBLE_AT[0] * size, y + BUBBLE_AT[1] * size, dict(size=size, open_=burst, alpha=1 - burst * burst))]
    else:
        # Pop! Wide awake with a hop, a shake of the head, and a sheepish grin.
        u = t - wake
        hop = math.sin(math.pi * min(1.0, u / 0.38))
        # It shakes its head: four turns a second, dying away, its shoulders following a
        # little and late, its ears flung out and trailing behind the turn, eyes screwed shut.
        fade = ramp(u, 0.75, 0.1) * math.exp(-2.4 * max(0.0, u - 0.75)) * (1 - ramp(u, 1.4, 0.15))
        shake = math.sin(2 * math.pi * 4.0 * (u - 0.75)) * fade
        whip = math.cos(2 * math.pi * 4.0 * (u - 0.75)) * fade
        late = math.sin(2 * math.pi * 4.0 * (u - 0.81)) * fade
        grin = hold(u, 1.5, 2.65, 0.22)
        startled = u < 0.74
        fling = 1 - ramp(u, 0.22, 0.55)
        shut = max(blink(u, 1.38), hold(u, 0.76, 1.5, 0.1)) if not startled else 0.0
        p.update(y=44 * hop, squash=-0.05 * hop + 0.09 * kick(u, 0.38, 7.0) * (u >= 0.38), sway=7.0 * (1 - ramp(u, 0.0, 0.18)),
                 arm_l=arm(58 * fling), arm_r=arm(58 * fling), foot_l=(0, 0, 0, -16 * hop, 0), foot_r=(0, 0, 0, -16 * hop, 0),
                 pupil=0.66 if startled else 1.0, mouth=0.42 * (1 - ramp(u, 0.4, 0.3)) + 0.22 * grin, head_yaw=30 * shake, twist=4 * late, head_tilt=4 * grin,
                 ears=((7 * abs(whip), 11 * whip), (7 * abs(whip), -11 * whip)), head_nod=-5 * hop + 3 * grin,
                 eyes=HAPPY if grin > 0.5 else lids(0, 0.5) if grin > 0.15 else lids(shut))
    return p


# ---- Berry Bowl
BOWL_R = 28.0                            # the bowl: half as wide
BOWL_YAW = 64.0                          # how far round to our right it is turned while it creeps up to the bowl and eats
BOWL_HELD = (0.0, 90.0, 72.0)            # the middle of the bowl's bottom when it is in its paws, in its body's own measurements
BOWL_PAW = (20.0, 95.0, 68.0)            # and where a paw reaches for to be under it: out from the middle, up and forward
BOWL_FROM = 214.0                        # how far to our right of it the bowl appears, on the sheet: what pops out
                                         # round it must stay inside the mate's window, 0.86 of a height from the anchor
BOWL_STEPS = 6                           # how many steps it creeps up to it in,
BOWL_STEP = 0.5                          # each this long, in seconds,
BOWL_GO = 4.5                            # from this moment on
# What is in the bowl: (what, where it lies from the middle of the bowl's bottom, in bowl
# radii across, up and towards its face, how big in radii, turned, rolled). The first three
# are taken out with a paw, in turn; it has the rest with its face in the bowl.
BOWL_FOOD = (
    ("aguav", (-0.30, 1.10, 0.28), 0.34, 20.0, 12.0),
    ("block_pink", (-0.36, 1.00, -0.26), 0.30, 30.0, 8.0),
    ("chesto", (0.02, 1.22, -0.02), 0.34, 0.0, -8.0),
    ("block_gold", (0.42, 1.00, 0.24), 0.28, -20.0, 10.0),
    ("aguav", (0.40, 1.04, -0.30), 0.30, 60.0, -14.0),
    ("block_blue", (0.04, 1.02, 0.52), 0.27, 10.0, -6.0),
    ("chesto", (-0.02, 1.00, -0.56), 0.29, 0.0, 10.0),
)


def bowl_gone(t):
    """How far it has crept towards the bowl by a moment, as a share of the way: a step at
    a time, each one starting and stopping."""
    u = (t - BOWL_GO) / BOWL_STEP
    i = min(BOWL_STEPS, max(0, math.floor(u)))
    return (i + ramp(u - i, 0.0, 1.0)) / BOWL_STEPS if i < BOWL_STEPS else 1.0


def bowl_way():
    """How far it creeps, on the sheet, in units: from where the bowl appears to where the
    bowl is when it is in its paws."""
    held = Model(dict(yaw=BOWL_YAW)).upper.at(BOWL_HELD)
    return BOWL_FROM - seen(held)[0]


def berry_bowl_travel(t):
    """How far the app has moved the mate by a moment of Berry Bowl, in units of the sheet.
    It creeps on the spot; the bowl, which hangs in the air where it appeared, is drawn
    coming towards it by as much."""
    return bowl_way() * bowl_gone(t)


def berry_bowl(t):
    """An action, twenty-one and a half seconds. A bowl heaped with berries and Poké Blocks pops out of
    thin air beside it, on a little cloud. It jumps; the smell reaches it, and it sniffs,
    turns, and creeps up to the bowl on tiptoe, nose first, paws out. It takes the bowl in
    its paws and breathes it in. It eats an Aguav Berry and a Poké Block from its paw,
    tosses a Chesto Berry up and catches it in its mouth, and then has the rest with its
    face in the bowl. It swallows, looks into the empty bowl, which pops away again, pats
    its belly, and burps. It starts and ends standing as in the idle clip.

    While it creeps, the app moves the mate (`berry_bowl_travel`), so it walks on the spot
    here and the bowl comes to it."""
    pop_at, there, held_at = 0.9, BOWL_GO + BOWL_STEPS * BOWL_STEP + 0.4, BOWL_GO + BOWL_STEPS * BOWL_STEP + 1.1
    picks = (10.0, 11.5, 13.0)           # when it starts on each of the three it takes with a paw
    feast, up_at, away = 14.9, 16.7, 19.0  # its face goes into the bowl; it comes up again; the bowl pops away
    turn_back = away + 1.75
    way = bowl_way()
    go = bowl_gone(t)
    facing = ramp(t, 3.0, 1.3) * (1 - ramp(t, turn_back, 0.6))        # 0 as it stands in the idle clip, 1 turned to the bowl
    yaw = FACING + (BOWL_YAW - FACING) * facing
    c, s = math.cos(math.radians(BOWL_YAW)), math.sin(math.radians(BOWL_YAW))
    p = dict(yaw=yaw)
    fx, things = [], []
    look, nod, turn_, tilt, mouth = [0.0, 0.0], 0.0, 0.0, 0.0, 0.0
    up = blink(t, 0.35)
    eyes = None
    arm_l, arm_r = REST, REST
    crouch = bow = squash = plump = breath = head_squash = 0.0

    # Where the bowl is. Until it is in its paws it hangs in the room, bobbing, where it
    # appeared: as the app moves the mate towards it, it is drawn coming the other way.
    rest = np.array(Model(dict(yaw=BOWL_YAW)).upper.at(BOWL_HELD))         # where it will be taken, in the room
    deep = eye().flat(rest)[2] / eye().far
    hung = rest + np.array([(1 - go) * way * deep, 5.0 + 3.0 * math.sin(2 * math.pi * t / 1.7), 0.0])
    took = ramp(t, held_at - 0.35, 0.35)                      # its paws come up under it, and it settles into them
    grown = 0.0 if t < pop_at else min(1.0, (t - pop_at) / 0.12) + 0.22 * settle(t, pop_at + 0.12, 3.0, 6.0)
    gone = ramp(t, away, 0.12)                                # it pops away again at the end
    bowl_tilt = lift = 0.0

    # ---- it appears: a light gathers in the air, and pop
    bx, by, _ = seen(hung + np.array([0.0, 0.5 * BOWL_R, 0.0]))
    if 0.25 <= t < pop_at + 0.1:
        g = ramp(t, 0.25, 0.6)
        fx.append(("glow", bx, by, dict(size=6 + 26 * g * (1 - ramp(t, pop_at, 0.1)), alpha=0.9, fixed=True)))
        for k in range(5):
            a = 2 * math.pi * (k / 5 + 0.6 * t)
            r = 34 * (1 - g) + 8
            fx.append(("star", bx + r * math.cos(a), by + r * math.sin(a), dict(size=3 + 4 * g, rot=140 * t + 30 * k, alpha=g * (1 - ramp(t, pop_at - 0.05, 0.1)), fixed=True)))
    u = t - pop_at
    if 0 <= u < 0.6:
        # Puffs of cloud roll outwards, and stars fly off.
        for k in range(6):
            a = 2 * math.pi * (k + 0.5) / 6
            r = 10 + 24 * (1 - math.exp(-5 * u))
            fx.append(("dust", bx + r * math.cos(a), by + 0.8 * r * math.sin(a), dict(size=15 - 6 * u, alpha=(1 - u / 0.6) ** 1.5)))
        for k in range(7):
            a = 2 * math.pi * (k / 7 + 0.07)
            r = 14 + 62 * u * (1 - 0.6 * u)
            fx.append(("star", bx + r * math.cos(a), by + 1.5 * r * math.sin(a) - 40 * u * u, dict(size=7 * (1 - u / 0.6) + 2, rot=300 * u + 50 * k, alpha=1 - (u / 0.6) ** 2, fixed=True)))
    if pop_at <= t < held_at + 0.3:
        # The little cloud it rides on, which drifts apart once it is taken.
        fade = (1 - ramp(t, held_at - 0.2, 0.5)) * min(1.0, (t - pop_at) / 0.2)
        cx, cy, _ = seen(hung + np.array([0.0, -6.0, 0.0]))
        spread = 10 * ramp(t, held_at - 0.2, 0.5)
        for k, (ox, oy, size) in enumerate(((-17, 0, 13), (0, -3, 16), (17, 0, 13), (-8, 5, 11), (9, 5, 11))):
            fx.append(("dust", cx + ox * (1 + 0.1 * spread) + 1.5 * math.sin(2 * math.pi * (t / 2.3 + 0.2 * k)), cy + oy - 0.6 * spread,
                       dict(size=size, alpha=0.95 * fade, back=True)))

    # ---- it jumps
    u = t - (pop_at + 0.06)
    if 0 <= u < 0.75:
        hop = math.sin(math.pi * min(1.0, u / 0.36))
        fling = 1 - ramp(u, 0.2, 0.5)
        p.update(y=34 * hop, sway=5 * fling, pupil=0.62)
        squash += -0.05 * hop + 0.09 * kick(u, 0.36, 7.0) * (u >= 0.36)
        arm_l = arm_r = arm(56 * fling, 0, 0, 0)
        p["foot_l"] = p["foot_r"] = (0, 0, 0, -16 * hop, 0)
        p["ears"] = ((8 * fling, -6 * fling), (8 * fling, -6 * fling))
        mouth = 0.4 * (1 - ramp(u, 0.45, 0.3))
        nod -= 5 * hop
        if 0.36 <= u < 0.7:
            fx.append(("dust", -40, 2, dict(size=13 * (1 - (u - 0.36) / 0.34), alpha=0.8 * (1 - (u - 0.36) / 0.34))))

    # ---- it stares at the bowl, and the smell reaches it
    stare = ramp(t, pop_at + 0.1, 0.2) * (1 - ramp(t, 3.0, 1.3))    # its head is turned to it until the rest of it has turned
    turn_ += 44 * stare
    look[0] += 4.5 * stare * (1 - ramp(t, 2.6, 0.4))
    tilt += 6 * hold(t, 1.75, 2.7, 0.3)
    up = max(up, blink(t, 1.6, 1.95))
    if pop_at + 0.9 <= t < there:
        p["pupil"] = 1.0 + 0.3 * ramp(t, 2.2, 0.4)                  # its eyes grow round
    # The smell: ribbons that wind from the bowl towards its nose, one after another.
    nose = where(dict(yaw=yaw, head_yaw=turn_), "cap", (0, 2, HEAD_FRONT))[1]
    for k in range(9):
        born = 1.3 + 0.75 * k
        age = (t - born) / 2.2
        if 0 < age < 1 and t < held_at + 0.2:
            x0, y0, _ = seen(hung + np.array([-0.3 * BOWL_R, 1.5 * BOWL_R, 0.0]))
            x = x0 + (nose[0] + 6 - x0) * age
            y = y0 + (nose[1] - 2 - y0) * age + 26 * math.sin(math.pi * age)
            fx.append(("whiff", x, y, dict(size=20.0, rot=12 + 26 * math.cos(math.pi * age), wave=0.9 * t + 0.31 * k,
                                           alpha=math.sin(math.pi * age) ** 0.7, fixed=True)))

    # ---- it sniffs, eyes shut, nose up, and turns to it
    sniffing = hold(t, 2.6, BOWL_GO + 0.2, 0.35)
    sniffs = sum(bump(t, at, 0.36) for at in (2.75, 3.25, 3.75, 4.2))
    nod -= 12 * sniffing + 4 * sniffs
    head_squash += -0.035 * sniffs
    breath += 1.2 * sniffs
    bow += 4 * sniffing
    if sniffing > 0.5:
        eyes = SHUT if t < 4.0 else lids(0.45, 0.2)

    # ---- it creeps up to it on tiptoe: nose first, paws out
    creeping = hold(t, BOWL_GO - 0.3, there, 0.3)
    if creeping > 0:
        step_ = way / BOWL_STEPS
        for key, side in (("foot_l", -1), ("foot_r", 1)):
            # Each foot stays where it is put while the floor goes back under it; the nearer
            # one is seen larger, so it covers less of the room for the same ground.
            mine = eye().flat((0.0, 0.0, FOOT[2] * c - side * FOOT[0] * s))[2] / eye().far
            at = lifted = toes = 0.0
            for i in range(BOWL_STEPS + 1):
                if (i % 2 == 0) != (side < 0):
                    continue
                start = BOWL_GO + BOWL_STEP * i - 0.04
                target = way if i >= BOWL_STEPS - 1 else step_ * (i + 1.5)
                v = (t - start) / 0.36
                if v >= 1:
                    at = target
                elif v > 0:
                    at = at + (target - at) * glide(v)
                    lifted, toes = 9 * math.sin(math.pi * v), -14 * math.sin(math.pi * v)
            along = (at - way * go) * mine
            p[key] = (side * along * c, lifted, along * s, toes, -FOOT_OUT * creeping)
        ph = math.pi * (t - BOWL_GO) / BOWL_STEP
        moving = hold(t, BOWL_GO, there - 0.4, 0.25)
        p.update(rock=2.6 * math.sin(ph) * moving)
        crouch += 5 * creeping + 2.5 * abs(math.sin(ph)) * moving
        bow += 5 * creeping
        nod -= 7 * creeping * (1 - sniffing) + 3 * abs(math.sin(2 * ph)) * moving
        tilt += 2.5 * math.sin(ph) * moving
        reach_ = creeping * (1 - took)
        arm_l = arm_r = arm(6 * reach_, 62 * reach_ + 5 * math.sin(2 * ph) * moving, 26 * reach_, 16 * reach_)
        if eyes is None and t >= BOWL_GO:
            eyes = lids(0.35, 0.25)                           # dreamy
        mouth = max(mouth, 0.12 * creeping)

    # ---- it takes the bowl in its paws, and breathes it in
    holding = took * (1 - ramp(t, away + 0.25, 0.3))
    hold_l, hold_r = reach(-1, (-BOWL_PAW[0], BOWL_PAW[1], BOWL_PAW[2]), rolled=-130.0, bent=20.0), reach(1, BOWL_PAW, rolled=-130.0, bent=20.0)
    if holding > 0:
        arm_l, arm_r = mix(arm_l, hold_l, holding), mix(arm_r, hold_r, holding)
    gasp = hold(t, there - 0.1, held_at + 0.3, 0.2)
    mouth = max(mouth, 0.5 * gasp)
    if gasp > 0.5:
        eyes, p["pupil"] = OPEN, 1.3
    deep_ = hold(t, held_at + 0.2, picks[0] - 0.15, 0.3)                # two long breaths of it
    sniffs = bump(t, held_at + 0.35, 0.55) + bump(t, held_at + 0.95, 0.55)
    nod += 20 * deep_ - 5 * sniffs
    breath += 1.8 * sniffs
    head_squash += -0.03 * sniffs
    if deep_ > 0.5:
        eyes = HAPPY
        _, (x, y, _) = where(dict(yaw=yaw, head_nod=18.0), "cap", (0, 4, HEAD_FRONT))
        for k in range(2):
            age = ((t - held_at - 0.2) / 0.6 + 0.5 * k) % 1.0
            fx.append(("whiff", x + 16 - 12 * age, y - 26 + 22 * age, dict(size=13.0, rot=70.0, wave=1.4 * t + 0.5 * k, alpha=math.sin(math.pi * age))))

    # ---- one at a time, from its paw: a berry, a block, and a berry tossed up and caught
    eaten = [None] * len(BOWL_FOOD)      # for each thing in the bowl, where it is instead, once it has left it; False once it is gone
    chews = []                           # (when it shut its mouth on something, what it was)
    pick_l = reach(-1, (-14.0, 112.0, 62.0), rolled=-90.0, bent=25.0)   # its paw at the bowl, palm up
    to_mouth = reach(-1, (-15.0, 127.0, 62.0), rolled=-90.0, bent=25.0) # and held up beside its mouth
    for n, start in enumerate(picks):
        u = t - start
        if u < 0:
            continue
        kind = BOWL_FOOD[n][0]
        size = BOWL_FOOD[n][2] * BOWL_R
        tossed = n == 2
        shut = 1.46 if tossed else 0.92                       # when its mouth shuts on it
        chews.append((start + shut, kind))
        if u >= shut:
            eaten[n] = False
            if not tossed and u < shut + 0.3:                 # its paw goes back under the bowl
                arm_l = mix(to_mouth, hold_l, ramp(u, shut, 0.3))
            continue
        dip, raise_ = ramp(u, 0.0, 0.3), ramp(u, 0.36, 0.34)
        if tossed:
            # Its paw comes up under the berry, dips, and flicks it into the air; its head
            # goes back, mouth wide, and it comes down in.
            flick = 0.62
            wind = bump(u, flick - 0.3, 0.3)
            arm_l = mix(mix(hold_l, pick_l, dip), mix(pick_l, to_mouth, 0.55), ramp(u, flick - 0.12, 0.16) - 0.25 * wind)
            arm_l = mix(arm_l, hold_l, ramp(u, flick + 0.3, 0.35))
            crouch += 5 * wind - 3 * bump(u, flick - 0.05, 0.4)
            waiting = ramp(u, flick, 0.25)
            nod -= 22 * waiting
            mouth = max(mouth, 0.95 * waiting)
            eyes = OPEN
        else:
            arm_l = mix(mix(hold_l, pick_l, dip), to_mouth, raise_)
            mouth = max(mouth, 0.8 * ramp(u, 0.5, 0.25))
            nod += 6 * raise_ - 4 * ramp(u, 0.5, 0.25)
            look[1] -= 2.5 * (1 - raise_)
        # It hops out of the bowl on to its paw; from there it is put in at its mouth, or
        # tossed up and comes down in.
        if tossed and u >= 0.62:
            eaten[n] = ("air", (u - 0.62) / (shut - 0.62))
        elif not tossed and u >= 0.74:
            eaten[n] = ("in", (u - 0.74) / (shut - 0.74))
        elif u >= 0.22:
            eaten[n] = ("paw", min(1.0, (u - 0.22) / 0.14))

    # ---- the rest, with its face in the bowl
    in_bowl = hold(t, feast, up_at, 0.3)
    greedy = hold(t, picks[2] + 1.65, feast + 0.2, 0.2)       # it looks at what is left, and grins
    if greedy > 0.4:
        eyes, p["pupil"] = lids(0.25, 0.45), 1.15
        mouth = max(mouth, 0.2 * greedy)
    lift += 9 * in_bowl
    bowl_tilt += 16 * in_bowl
    munch = max(0.0, math.sin(2 * math.pi * 3.5 * (t - feast))) * hold(t, feast + 0.25, up_at - 0.15, 0.15)
    nod += 24 * in_bowl + 5 * munch
    bow += 3 * in_bowl
    mouth = max(mouth, 0.3 * in_bowl + 0.3 * munch)
    head_squash += 0.03 * munch
    tilt += 4 * math.sin(2 * math.pi * 1.75 * (t - feast)) * in_bowl
    if in_bowl > 0.5:
        eyes = HAPPY
    for n in range(3, len(BOWL_FOOD)):
        went = feast + 0.4 + 0.33 * (n - 3)
        if t >= went:
            eaten[n] = False
            chews.append((went, BOWL_FOOD[n][0]))
    sunk = ramp(t, feast + 0.3, up_at - feast - 0.5)          # what it is heaped with goes down as it eats
    if feast + 0.3 <= t < up_at - 0.1:
        chews.append((feast + 0.3 + 0.28 * math.floor((t - feast - 0.3) / 0.28), "heap"))

    # ---- it comes up with its cheeks full, chews, and swallows
    u = t - up_at
    if 0 <= u < 1.4:
        full = 1 - ramp(u, 0.95, 0.25)
        chew = max(0.0, math.sin(2 * math.pi * 2.2 * (u - 0.1))) * (0.1 < u < 0.9)
        gulp = bump(u, 0.92, 0.32)
        head_squash += 0.06 * full + 0.03 * chew
        mouth = max(mouth, 0.16 * chew)
        nod += 4 * chew + 10 * gulp - 5 * bump(u, 0.7, 0.25)
        tilt += 3 * math.sin(2 * math.pi * 2.2 * u) * (u < 0.9)
        plump += 0.05 * bump(u, 1.0, 0.35)
        breath += 1.5 * bump(u, 0.98, 0.38)
        eyes = HAPPY

    # ---- the bowl is empty. It looks into it, and it pops away
    peer = hold(t, up_at + 1.35, away + 0.1, 0.2)
    nod += 16 * peer
    look[1] -= 3.5 * peer
    tilt += 5 * hold(t, up_at + 1.8, away, 0.25)
    if peer > 0.5:
        eyes = lids(max(0.3, blink(t, away - 0.75, away - 0.4)), 0.0)
    u = t - away
    if 0 <= u < 0.5:
        hx, hy, _ = seen(Model(dict(yaw=yaw)).upper.at((0.0, BOWL_HELD[1] + 0.5 * BOWL_R, BOWL_HELD[2])))
        for k in range(5):
            a = 2 * math.pi * (k + 0.25) / 5
            r = 10 + 44 * (1 - math.exp(-6 * u))
            fx.append(("dust", hx + r * math.cos(a), hy + 0.7 * r * math.sin(a), dict(size=15 - 10 * u, alpha=(1 - u / 0.5) ** 1.5)))
        for k in range(5):
            a = 2 * math.pi * (k / 5 + 0.1)
            r = 14 + 120 * u * (1 - 0.7 * u)
            fx.append(("star", hx + r * math.cos(a), hy + r * math.sin(a), dict(size=6 * (1 - u / 0.5) + 2, rot=260 * u + 40 * k, alpha=1 - (u / 0.5) ** 2)))
        p["pupil"] = 0.75
        eyes = OPEN
        nod -= 6 * bump(u, 0.0, 0.4)
        squash += -0.02 * bump(u, 0.0, 0.3)

    # ---- it pats its belly, sighs, and burps
    u = t - (away + 0.5)
    if 0 <= u < 1.9:
        pat = hold(u, 0.0, 1.0, 0.25)
        taps = min(1.0, max(0.0, 1.6 * math.sin(2 * math.pi * 3 * (u - 0.25)))) * hold(u, 0.2, 0.95, 0.1)
        if pat > 0:
            arm_l = mix(arm_l, mix(on_belly(-1, 1.0), on_belly(-1), taps), pat)
        plump += 0.06 * hold(u, 0.0, 1.4, 0.3) + 0.03 * taps
        breath += 1.6 * bump(u, 0.15, 0.9)
        tilt += 4 * pat
        burp = bump(u, 1.05, 0.22)
        mouth = max(mouth, 0.34 * burp)
        nod -= 7 * burp
        head_squash += -0.04 * burp
        if 1.05 <= u < 1.4:
            _, (x, y, _) = where(dict(yaw=yaw), "jaw", (0, MOUTH_Y + 2, HEAD_FRONT))
            age = (u - 1.05) / 0.35
            fx.append(("pop", x + 10 + 16 * age, y + 6 + 12 * age, dict(size=4.0 + 3 * age, open_=age, alpha=1 - age * age)))
        eyes = HAPPY if u < 1.03 else OPEN if u < 1.35 else lids(blink(u, 1.5))

    # ---- chewing what it has just shut its mouth on, and the crumbs
    for at, kind in chews:
        chew = t - at
        if not 0 <= chew < 0.75:
            continue
        if kind != "heap" and t < feast:
            going = max(0.0, math.sin(2 * math.pi * 2.6 * (chew - 0.06))) * (0.06 < chew < 0.62)
            head_squash += 0.07 * kick(chew, 0.0, 9.0) + 0.03 * going
            mouth = max(mouth, 0.2 * going)
            nod += 4 * going + 6 * bump(chew, 0.6, 0.15)
            tilt += 3 * math.sin(2 * math.pi * 2.6 * chew)
            eyes = HAPPY
        _, (mx, my, _) = where(dict(yaw=yaw, head_nod=nod), "jaw", (0, MOUTH_Y, 0.9 * HEAD_FRONT))
        for k in range(3 if kind == "heap" else 4):
            rnd = random.Random(int(at * 100) * 7 + k)
            age = chew / 0.7
            if 0.03 < age < 1:
                fx.append(("crumb", mx + rnd.uniform(-10, 60) * age ** 0.6, my + rnd.uniform(10, 50) * age - 120 * age * age,
                           dict(size=rnd.uniform(3.0, 4.6), rot=rnd.uniform(0, 180) + 300 * age, alpha=1 - age ** 3, tint=kind)))

    # ---- the pose, and then the bowl and what is in it, which need the pose to be placed
    p.update(crouch=crouch, bow=bow, squash=squash, plump=plump, breath=breath, head_squash=head_squash, mouth=min(1.0, mouth),
             head_nod=nod, head_yaw=turn_, head_tilt=tilt, look=tuple(look), arm_l=arm_l, arm_r=arm_r,
             eyes=eyes if eyes is not None else lids(min(1.0, up)))
    if grown > 0 and gone < 1:
        m = Model(p)
        in_paws = np.array(m.upper.at((BOWL_HELD[0], BOWL_HELD[1] + lift + 2.5 * settle(t, held_at, 3.0, 6.0), BOWL_HELD[2] - 0.35 * lift)))
        bottom = hung + (in_paws - hung) * took
        size = BOWL_R * grown * (1 - gone)
        # Turned so that it tips towards its face, about the line from one paw to the other.
        turn = yaw + 90.0
        frame = ry(turn) @ rz(bowl_tilt)
        held = took > 0.99
        things.append(("bowl", tuple(bottom), size, turn, bowl_tilt, held))
        if sunk < 0.97:
            things.append(("heap", tuple(bottom + frame @ np.array([0.0, (0.52 - 0.5 * sunk) * size, 0.0])), size * (1 - 0.25 * sunk), turn, bowl_tilt, held))
        lips = 0.5 * (m.cap.at((0, MOUTH_Y, 0.9 * HEAD_FRONT)) + m.jaw.at((0, MOUTH_Y, 0.9 * HEAD_FRONT)))
        for (kind, (ox, oy, oz), big, turned_, rolled), where_ in zip(BOWL_FOOD, eaten):
            if where_ is False:
                continue
            # (Across the bowl is towards its face, as the bowl is turned.)
            at = bottom + frame @ (np.array([oz, oy, ox]) * size)
            item = big * size
            if where_ is not None:
                how, v = where_
                on_paw = m.palms[0] + m.palm_ways[0] * (item + 1.0)
                if how == "paw":
                    at = at + (on_paw - at) * glide(v)
                    at[1] += 10.0 * v * (1 - v)
                elif how == "in":
                    at = on_paw + (lips - on_paw) * glide(v)
                else:
                    at = on_paw + (lips + np.array([0.0, 4.0, 0.0]) - on_paw) * v
                    at[1] += 260.0 * v * (1 - v)
                    rolled += 500 * v
            things.append((kind, tuple(at), item, turn + turned_, bowl_tilt + rolled, held or where_ is not None))
    p["things"], p["fx"] = things, fx
    return p


def dangle(t):
    """Picked up: it hangs there, swinging a little, eyes wide and its mouth open, arms out,
    its feet hanging down and paddling."""
    ph = 2 * math.pi * t / 0.8
    s = math.sin(ph)
    return dict(yaw=14.0, pivot=300.0, lean=4.0 * s, squash=-0.05, pupil=0.72, mouth=0.22, head_nod=7.0, head_tilt=-3 * s, look=(0, -3),
                arm_l=arm(46 + 9 * math.sin(ph + 0.6), 6), arm_r=arm(46 + 9 * math.sin(ph + 2.4), 6),
                foot_l=(0, -13 + 6 * math.sin(2 * ph), 0, -26 + 16 * math.sin(2 * ph), 4),
                foot_r=(0, -13 - 6 * math.sin(2 * ph), 0, -26 - 16 * math.sin(2 * ph), 4))


def falling(t):
    """Dropping through the air: arms flung up and fluttering, mouth wide open, its ears
    streaming back, feet kicking."""
    ph = 2 * math.pi * t / 0.32
    s, c = math.sin(ph), math.cos(ph)
    return dict(yaw=14.0, squash=-0.08, pupil=0.6, mouth=0.92, head_nod=-9.0, arm_l=arm(108 + 8 * s, -8 + 5 * c), arm_r=arm(108 - 8 * s, -8 - 5 * c),
                foot_l=(3, -4 + 5 * s, 6 * c, -24, 8), foot_r=(3, -4 - 5 * s, -6 * c, -24, 8), plump=-0.03, still=1.0,
                ears=((9 + 4 * s, 8.0 + 3 * c), (9 - 4 * s, 8.0 - 3 * c)), hem=(0.0, 0.0))


CLIPS = {
    # key: (file, menu name or None, the clip, how long it is in seconds, frames a second, does it repeat, does it stand on the floor)
    "idle": ("idle.webp", None, idle, 10.0, 12, True, True),
    "walk": ("walk.webp", None, walk, 0.64, 25, True, True),
    "sit": ("sit.webp", None, sit, 9.0, 12, True, True),
    "sleep": ("sleep.webp", None, sleep, 4.0, 10, True, True),
    "dance": ("dance.webp", "Tummy Bop", bop, 1.0, 20, True, True),
    "dance_belly_drum": ("dance_belly_drum.webp", "Belly Drum", belly_drum, 4.0, 20, True, True),
    "dance_metronome": ("dance_metronome.webp", "Metronome", metronome, 4.0, 20, True, True),
    "dance_apple_toss": ("dance_apple_toss.webp", "Apple Toss", apple_toss, 4.0, 20, True, True),
    "action_nod_off": ("action_nod_off.webp", "Nod Off", nod_off, 7.5, 20, False, True),
    "action_berry_bowl": ("action_berry_bowl.webp", "Berry Bowl", berry_bowl, 21.5, 20, False, True),
    "drag": ("drag.webp", None, dangle, 0.8, 20, True, False),
    "fall": ("fall.webp", None, falling, 0.32, 25, True, False),
}

# Where an action takes the mate, which the app does while the clip plays on the spot: the
# function that says how far it has got by a moment, in units of the sheet, and the moments
# between which it moves.
TRAVEL = {"action_berry_bowl": (berry_bowl_travel, BOWL_GO, BOWL_GO + BOWL_STEPS * BOWL_STEP)}

SHOWCASE = [
    # The picture in the README (docs/munchlax.png): name, clip, the moment shown (s).
    ("Idle", "idle", 0.0),
    ("Walking", "walk", 0.08),
    ("Tummy Bop", "dance", 0.1),
    ("Belly Drum", "dance_belly_drum", 1.3),
    ("Metronome", "dance_metronome", 2.2),
    ("Apple Toss", "dance_apple_toss", 1.8),
    ("Nod Off", "action_nod_off", 4.5),
    ("Napping", "sleep", 1.0),
]
HEIGHT = 150                                # how tall it stands on screen at 100%, in pixels
QUALITY = 94                                # of the saved WebP's colours; how see-through each pixel is, is kept exact
ANCHOR = ((0 - X0) * OUT, (Y1 - 0) * OUT)   # where the anchor's point of the floor is on the sheet, in pixels


def frames_of(key):
    """A clip as a list of [pose, milliseconds]: sampled, given its springs, and with
    moments that are the same run together."""
    _, _, clip, seconds, fps, loop, stands = CLIPS[key]
    count = max(1, int(round(seconds * fps)))
    poses = springs([clip(i / fps) for i in range(count)], fps, loop)
    if not loop:
        # An action ends standing exactly as the idle clip begins, so that nothing jumps
        # when the app goes back to that.
        poses[-1] = springs([idle(0.0)] * 3, fps, False)[0]
    if stands:
        poses = [stood(pose) for pose in poses]
    frames = []
    for pose in map(neat, poses):
        if frames and frames[-1][0] == pose:
            frames[-1][1] += 1000.0 / fps
        else:
            frames.append([pose, 1000.0 / fps])
    return frames


def draw(pose):
    return to_image(render(dict(pose)))


def draw_all(poses):
    """Draws every frame, on all the processor's cores where the system can fork."""
    shapes()                                                # made here once, not again by each of the workers
    try:
        ctx = multiprocessing.get_context("fork")
    except ValueError:                                      # Windows: one at a time
        return [draw(p) for p in poses]
    with ctx.Pool() as pool:
        return pool.map(draw, poses, chunksize=1)


def pose_at(key, moment):
    at = 0.0
    frames = frames_of(key)
    for pose, ms in frames:
        if at + ms / 1000.0 > moment:
            return pose
        at += ms / 1000.0
    return frames[-1][0]


def drawn(images):
    """The box round what is drawn in some frames, as the app finds it: every pixel that is
    more than a little solid in any of them."""
    used = np.max([np.asarray(im)[..., 3] for im in images], axis=0) > 12
    cols, rows = np.nonzero(used.any(axis=0))[0], np.nonzero(used.any(axis=1))[0]
    return int(cols[0]), int(rows[0]), int(cols[-1]) + 1, int(rows[-1]) + 1


def saved(path):
    """The frames of a clip that was saved earlier."""
    im = Image.open(path)
    frames = []
    for i in range(getattr(im, "n_frames", 1)):
        im.seek(i)
        frames.append(im.convert("RGBA"))
    return frames


def showcase(path):
    """Draws the picture of it in the README: a moment from each of several clips side by
    side, each standing on its shadow with its name underneath, like the pictures of the
    other characters."""
    height, tall = 620, 296                                 # of the picture, and of Munchlax standing in it, in pixels
    floor = height - 92
    frames = draw_all([pose_at(key, moment) for _, key, moment in SHOWCASE])
    box = drawn(frames[:1])
    k = tall / (box[3] - box[1])
    frames = [im.resize((round(im.width * k), round(im.height * k)), Image.LANCZOS) for im in frames]
    at = (ANCHOR[0] * k, ANCHOR[1] * k)
    shots = [(label, im, drawn([im])) for (label, _, _), im in zip(SHOWCASE, frames)]
    widths = [int(max(260, box[2] - box[0] + 60, 2 * abs(at[0] - (box[0] + box[2]) / 2) + 240)) for _, _, box in shots]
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
        under = left + at[0]
        shadow = Image.new("RGBA", (width * 3, 120 * 3))
        ImageDraw.Draw(shadow).ellipse(((under - x - 108) * 3, (60 - 19) * 3, (under - x + 108) * 3, (60 + 19) * 3), fill=(14, 12, 34, 150))
        page.alpha_composite(shadow.resize((width, 120), Image.LANCZOS), (x, floor - 60))
        page.alpha_composite(frame, (int(round(left)), int(round(floor - at[1]))))
        ImageDraw.Draw(page).text((x + 20, height - 40), label, font=font, fill=(255, 255, 255, 255))
        x += width
    page.convert("RGB").save(path, optimize=True)
    print(f"{path}: {page.width}x{page.height}")


def turn_sheet(path):
    """The model standing, seen from eight sides: for looking at when its shape is changed."""
    shots = draw_all([dict(yaw=45.0 * k) for k in range(8)])
    box = (int(ANCHOR[0] - 160 * OUT), int(ANCHOR[1] - 310 * OUT), int(ANCHOR[0] + 160 * OUT), int(ANCHOR[1] + 40 * OUT))
    page = Image.new("RGBA", (4 * (box[2] - box[0]), 2 * (box[3] - box[1])), (255, 255, 255, 255))
    for k, im in enumerate(shots):
        page.alpha_composite(im.crop(box), ((k % 4) * (box[2] - box[0]), (k // 4) * (box[3] - box[1])))
    page.convert("RGB").save(path)
    print(path)


def check(built):
    """Says so if a clip that was just built reaches outside what the app will show of it.
    Everything is measured in heights, a height being how tall the idle clip's drawing is:
    the mate's window reaches at least 0.85 of one to each side of the anchor, 1.81 above
    it and 0.14 below; and while the mate stands, walks, sits or sleeps, Windows cuts the
    window down to a smaller box round it."""
    if not built or not ("idle" in built or (PACK / CLIPS["idle"][0]).exists()):
        return
    left, top, right, bottom = built["idle"][0] if "idle" in built else drawn(saved(PACK / CLIPS["idle"][0]))
    tall = bottom - top
    aspect = min(2.5, max(0.3, (right - left) / tall))
    for key, ((left, top, right, bottom), (ax, ay)) in built.items():
        resting = key in ("idle", "walk", "sit", "sleep")
        most = (max(0.5 * aspect, 0.2 + 0.2 * aspect) + 0.16, 1.22, 0.10) if resting else (max(0.85, (aspect + 1) / 2), 1.81, 0.14)
        reach = (max(ax - left, right - ax) / tall, (ay - top) / tall, (bottom - ay) / tall)
        if any(r > m for r, m in zip(reach, most)):
            print(f"  {key}: reaches {reach[0]:.2f} of a height to the side, {reach[1]:.2f} up and {reach[2]:.2f} down, and "
                  f"{'a resting mate is cut to' if resting else 'the window is'} {most[0]:.2f}, {most[1]:.2f} and {most[2]:.2f}")


def main():
    args = sys.argv[1:]
    only = [a for a in args if not a.startswith("--")]
    for name in only:
        if name not in CLIPS:
            sys.exit(f"no clip called {name}; there are: {', '.join(CLIPS)}")
    for option in args:
        if option.startswith("--") and option not in ("--sheet", "--turn", "--showcase"):
            sys.exit(f"no option called {option}; there are --sheet, --turn and --showcase")
    if "--turn" in args:
        return turn_sheet(HERE / "turn.png")
    if "--showcase" in args:
        return showcase(PACK.parent.parent / "docs" / "munchlax.png")

    old = json.loads((PACK / "character.json").read_text()) if (PACK / "character.json").exists() else {}
    manifest = {"name": "Munchlax", "height": old.get("height", HEIGHT), "facing": "right", "removeBackground": False, "clips": {}}
    sheet_rows, built, unpacked, travels = [], {}, {}, {}
    for key, (file, name, *_) in CLIPS.items():
        clip = {"file": file, "anchor": old.get("clips", {}).get(key, {}).get("anchor", [round(v, 1) for v in ANCHOR])}
        if name:
            clip["name"] = name
        if key in TRAVEL:
            # How far it has got at each frame while it moves, in its own heights: a height
            # being how tall the idle clip is drawn, as the app has it.
            far, start, end = TRAVEL[key]
            fps = CLIPS[key][4]
            travels[key] = [[round(start + i / fps, 2), round(far(start + i / fps) / IDLE_TALL, 4)] for i in range(int(round((end - start) * fps)) + 1)]
            clip["travel"] = f"@travel {key}@"
        if only and key not in only:
            # A clip that is not built this time keeps the entry it had, and has none if it never had one.
            if key in old.get("clips", {}):
                manifest["clips"][key] = clip
            continue
        manifest["clips"][key] = clip
        frames = frames_of(key)
        images = draw_all([pose for pose, _ in frames])
        # Keep only the part of the sheet the clip uses: the app unpacks every pixel of
        # every frame, so empty margins would only cost memory.
        boxes = [im.getbbox() for im in images]
        x0, y0 = max(0, min(b[0] for b in boxes) - 2), max(0, min(b[1] for b in boxes) - 2)
        x1 = min(images[0].width, max(b[2] for b in boxes) + 2)
        y1 = min(images[0].height, max(b[3] for b in boxes) + 2)
        if x0 == 0 or y0 == 0 or x1 == images[0].width or y1 == images[0].height:
            print(f"  {key}: something reaches the edge of the sheet and may be cut off")
        images = [im.crop((x0, y0, x1, y1)) for im in images]
        clip["anchor"] = [round(ANCHOR[0] - x0, 1), round(ANCHOR[1] - y0, 1)]
        built[key] = (drawn(images), clip["anchor"])
        if key == "idle":
            # The app draws the idle clip `height` pixels tall, all of it, measured as
            # `drawn` does: so that standing still it is HEIGHT tall, the number has to
            # allow for anything in the clip that reaches higher than that.
            high = built[key][0][3] - built[key][0][1]
            box = drawn([draw(stand(idle(0.0)))])
            manifest["height"] = int(round(HEIGHT * high / (box[3] - box[1])))
            if abs(high / OUT - IDLE_TALL) > 0.01 * IDLE_TALL:
                print(f"  the idle clip is {high / OUT:.1f} units tall: set IDLE_TALL to that and build the walk again, or its feet will slip")
        # Whole 10 ms steps, rounded on the running total so a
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
        unpacked[key] = len(images) * images[0].width * images[0].height * 4 / 2 ** 20
        print(f"{file}: {len(images)} frames of {images[0].width}x{images[0].height}, {sum(durations) / 1000:.2f}s, "
              f"{path.stat().st_size // 1024} KB, {unpacked[key]:.1f} MB unpacked", flush=True)

    text = json.dumps(manifest, indent=2) + "\n"
    for key, pairs in travels.items():                      # a long list, so several pairs to a line
        lines = [", ".join(json.dumps(pair) for pair in pairs[i:i + 6]) for i in range(0, len(pairs), 6)]
        text = text.replace(f'"@travel {key}@"', "[\n" + ",\n".join(" " * 8 + line for line in lines) + "\n      ]")
    (PACK / "character.json").write_text(text)
    check(built)
    if len(unpacked) == len(CLIPS):
        rest = sum(v for key, v in unpacked.items() if not key.startswith("action"))
        print(f"unpacked: {sum(unpacked.values()):.0f} MB in all, {rest:.0f} MB without the action; the idle clip alone is {unpacked['idle']:.0f} MB")
    mine = {clip[0] for clip in CLIPS.values()}
    for stray in sorted(f.name for f in PACK.iterdir() if f.suffix.lower() in (".webp", ".png", ".gif", ".jpg") and f.name not in mine):
        print(f"note: {stray} was not written by this run; the app will load it as a clip of its own")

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
