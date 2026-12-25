#!/usr/bin/env python3
"""Draws Snorlax in 3D (procedural SDF raymarching) and builds every animation in the pack.

    python3 make_frames.py                 # writes all 19 clips and character.json into ../
    python3 make_frames.py --sheet         # also saves sheet.png, frames of every clip on one page
    python3 make_frames.py idle walk       # rebuilds only the clips named
    python3 make_frames.py --turn          # saves turn.png: 8-angle turnaround sheet
    python3 make_frames.py --showcase      # saves showcase.png: multi-pose showcase strip

No external mesh or image is read. Snorlax is modelled in 3D as smooth signed-distance
solids (cross-section lathes, superellipsoid cushions, capsules, and 3D food props) and
raymarched fresh for every frame with studio soft key lighting, ambient occlusion, soft
cast shadows, directional upper-left sunlight rim, springs, and automatic floor grounding.

Requires only numpy and pillow. Because this folder starts with "_", DeskDancer ignores it
at runtime.
"""
from __future__ import annotations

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
PACK = Path(os.environ.get("SNORLAX_OUT_DIR", str(HERE.parent)))
F = np.float32

# ---------------------------------------------------------------- sizes & camera
OUT = float(os.environ.get("SNORLAX_OUT", 1.0))
SS = int(os.environ.get("SNORLAX_SS", 2))
X0, Y0, X1, Y1 = -280, -50, 280, 410
W, H = round((X1 - X0) * OUT), round((Y1 - Y0) * OUT)

CAM_UP, CAM_FAR, CAM_DOWN = 162.0, 620.0, 4.0

# Standing height of the idle clip in sheet units (used to lock walk stride to WalkSpeed=0.55).
IDLE_TALL = 350.0

# ---------------------------------------------------------------- Snorlax 3D proportions
# Head: full plush dome with high crown & deep skull matching 3D reference turnaround
HEAD = (0.0, 232.0, 7.0)
HEAD_RX, HEAD_FRONT, HEAD_BACK = 76.5, 78.5, 85.0
HEAD_UP, HEAD_DOWN = 66.5, 54.0
HEAD_N_UP, HEAD_N_DOWN = 2.24, 2.45
HEAD_SQUARE = 2.0
NECK = (0.0, 186.0, 6.0)

# Cream face mask: 3D hooded cheek wrap + deep iconic V-shaped widow's peak
FACE_RX, FACE_RY, FACE_Y = 63.0, 55.5, -2.5
PEAK_TOP = 48.5
PEAK_TIP = 24.5
PEAK_SLOPE = 0.76

# Calm horizontal sleeping/smiling eyes & wide mouth with two bold lower underbite fangs
EYE = (24.5, 13.0)
EYE_W = 15.0
EYE_THICK = 1.05
MOUTH_Y = -3.5
MOUTH_W = 18.0
TOOTH = (14.5, 3.3, 6.8)
TOOTH_FLAT = 1.8

# Ears: wide-based plush cat-bear triangles rooted slightly back on crown
EAR_ROOT = (47.0, 39.5, -6.5)
EAR_LONG, EAR_WIDE, EAR_DEEP = 48.5, 32.0, 27.5
EAR_BLUNT = 0.72
EAR_LEAN = (1.2, 6.0)
EAR_SINK = 16.0

# Body: full wide beanbag/pear lower flanks settling right over the feet + smooth convex back
BODY_AT = (10.0, 34.0, 74.0, 118.0, 158.0, 192.0, 222.0)
BODY_WIDE = (95.5, 124.5, 129.5, 120.0, 100.0, 76.0, 49.5)
BODY_FRONT = (82.0, 122.0, 140.5, 136.5, 115.0, 90.5, 60.5)
BODY_BACK = (83.0, 121.0, 128.0, 121.5, 104.5, 80.5, 53.5)
HIP = (0.0, 44.0, 0.0)
SOFT = 1.5

# Arms: sweeping paddle arms (~66.5 deg) with 5 white claws visible in both Front 3/4 and Profile
SHOULDER = (74.5, 180.5, 3.5)
ARM_OUT, ARM_FORWARD = 66.5, 7.5
ARM_ROLL, ARM_BENT = 34.0, 9.0
ARM_LONG = 116.5
ARM_AT = (0.0, 0.25, 0.58, 0.86, 1.0)
ARM_CAP = 20.0
ARM_END = (13.5, 12.5)
ARM_THICK = (19.5, 24.5, 24.0, 19.5, 13.0)
ARM_WIDE = (31.0, 36.5, 36.0, 32.0, 25.5)
ARM_JOIN = 16.5
ARM_CURVE_IN = 0.00075
ELBOW = 0.45
HAND_CLAWS = (5, 5.8, 12.5, 1.05)

# Feet & stubby legs: plump rounded 3D pillow paws + sole-only brown pads + 3 bold conical claws
LEG_HIP = (58.0, 38.0, 4.0)
LEG_R = (23.0, 16.0)
FOOT = (77.5, 0.0, 12.5)
FOOT_R = (42.0, 19.5, 57.5)
FOOT_UP = 10.5
FOOT_OUT = 19.5
CLAW = (18.5, 9.0, 1.4, 44.0, 63.0, 9.5)

# Props for Snack Feast & Apple/Berry dances
APPLE_R = 19.0
BOWL_R = 36.0

# ---------------------------------------------------------------- colours & studio lighting
def rgb(r, g, b):
    return np.array([r, g, b], np.float32) / 255.0


TEAL = (rgb(18, 136, 180), rgb(2, 64, 104), rgb(9, 105, 149))
CREAM = (rgb(253, 250, 240), rgb(194, 144, 138), rgb(238, 212, 196))
FOOT_CREAM = (rgb(253, 250, 240), rgb(212, 176, 168), rgb(244, 224, 212))
PAD_BROWN = (rgb(152, 106, 80), rgb(92, 58, 44), rgb(124, 84, 62))
WHITE = (rgb(255, 255, 254), rgb(208, 200, 206))
CLAW_WHITE = (rgb(255, 255, 254), rgb(204, 196, 202))
LINE = rgb(52, 44, 48)
MOUTH = (rgb(164, 52, 72), rgb(96, 26, 48))
TONGUE = (rgb(242, 136, 154), rgb(196, 92, 120))

RED = (rgb(236, 56, 48), rgb(150, 22, 40))
STALK = (rgb(122, 82, 46), rgb(80, 50, 30))
LEAF = (rgb(112, 194, 72), rgb(50, 124, 60))
BOWL = (rgb(234, 98, 74), rgb(144, 46, 62))
BOWL_RIM = (rgb(252, 240, 214), rgb(186, 170, 172))
HEAP = (rgb(230, 138, 164), rgb(146, 72, 110))
ORAN = (rgb(74, 158, 238), rgb(36, 84, 156))
SITRUS = (rgb(250, 204, 68), rgb(178, 122, 34))

BUBBLE = rgb(190, 232, 255)
DUST = rgb(224, 214, 198)
SPARK = rgb(255, 214, 62)
SPARK_LIGHT = rgb(255, 246, 182)
WHIFF = rgb(255, 238, 206)

# Fixed screen-space studio lighting (upper-left key + directional upper-left golden rim)
LIGHT = (-0.40, 0.58, 0.62)
TURN = (-0.46, 0.66, 0.30)
SHUT_IN = (0.06, 0.74)
CREASE_TINT = (0.86, 0.79, 0.82)
CREASE_FROM = 0.42
SHADOW = 0.36

# Directional upper-left rim only (eliminates yellow paint stripe on front/right shoulders)
RIM_WAY = (-0.68, 0.73)
RIM_LIGHT = rgb(252, 242, 192)
COOL_RIM_WAY = (0.72, -0.35)
COOL_RIM_LIGHT = rgb(110, 178, 214)
OUTLINE = (0.11, 0.86)


# ---------------------------------------------------------------- transforms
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
    def __init__(self, M=None, t=(0, 0, 0)):
        self.M = np.eye(3) if M is None else np.asarray(M, float)
        self.t = np.asarray(t, float)

    def then(self, M=None, t=(0, 0, 0), about=None):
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
        inv = np.linalg.inv(self.M)
        self.inv = [[F(v) for v in row] for row in inv]
        self.t32 = [F(v) for v in self.t]
        self.shrink = F(1.0 / max(np.linalg.svd(inv, compute_uv=False).max(), 1e-6))
        return self

    def local(self, x, y, z):
        i, t = self.inv, self.t32
        dx, dy, dz = x - t[0], y - t[1], z - t[2]
        return (
            i[0][0] * dx + i[0][1] * dy + i[0][2] * dz,
            i[1][0] * dx + i[1][1] * dy + i[1][2] * dz,
            i[2][0] * dx + i[2][1] * dy + i[2][2] * dz,
        )


# ---------------------------------------------------------------- SDF solids
def glide(a):
    a = np.clip(a, 0.0, 1.0)
    return a * a * (3 - 2 * a)


def melt(a, b, k):
    h = np.clip(F(0.5) + F(0.5) * (b - a) / F(k), 0.0, 1.0)
    return a * h + b * (1 - h) - F(k) * h * (1 - h)


def egg(x, y, z, rx_, ry_, rz_):
    k0 = np.sqrt((x / rx_) ** 2 + (y / ry_) ** 2 + (z / rz_) ** 2)
    k1 = np.sqrt((x / (rx_ * rx_)) ** 2 + (y / (ry_ * ry_)) ** 2 + (z / (rz_ * rz_)) ** 2)
    return k0 * (k0 - 1) / np.maximum(k1, F(1e-6))


def cushion(x, y, z, rx_, ry_up, ry_down, rz_):
    """Plump 3D rounded pillow foot: dome on top, softly bevelled convex sole underneath."""
    ry_ = np.where(y >= 0, F(ry_up), F(ry_down))
    nx = (x / F(rx_)) ** 2
    nz = (z / F(rz_)) ** 2
    ny = (np.abs(y) / ry_) ** F(2.4)
    k0 = (nx + ny + nz) ** F(0.5)
    return (k0 - F(1.0)) * F(min(rx_, ry_up, ry_down, rz_) * 0.85)


def rod(x, y, z, a, b, r1, r2):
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


def spline(at, values):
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


class Lathe:
    CELL = 0.60
    EASE = 10.0
    ROOM = 18.0

    def __init__(self, start, end, wide, front, back=None, square=2.0):
        cell = self.CELL
        self.square = square
        t = np.linspace(start, end, max(12, int(round((end - start) / (2 * cell))) + 1))
        w = np.maximum(np.asarray(wide(t), float), 0.0)
        self.at0, self.per, self.count = F(start), F((len(t) - 1) / (end - start)), len(t)
        fat = np.nonzero(w >= 0.2 * w.max())[0]

        def share(depth):
            ratio = np.asarray(depth(t), float) / np.maximum(w, 1e-9)
            ratio = ratio[np.clip(np.arange(len(t)), fat[0], fat[-1])]
            return np.clip(ratio, 0.25, 4.0).astype(np.float32)

        self.front = share(front)
        self.back = self.front if back is None else share(back)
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
        out_r = np.maximum(r - self.r_max, 0.0)
        out_t = np.maximum(np.maximum(self.low - t, t - self.t_max), 0.0)
        d = np.where((out_r > 0) | (out_t > 0), np.sqrt(d * d + out_r * out_r + out_t * out_t), d)
        return d * np.minimum(c, F(1.0))


def head_outline(y):
    y = np.asarray(y, float)
    n = np.where(y > 0, HEAD_N_UP, HEAD_N_DOWN)
    return np.clip(1 - (np.abs(y) / np.where(y > 0, HEAD_UP, HEAD_DOWN)) ** n, 0.0, 1.0) ** (1 / n)


def ear_outline(t):
    t = np.asarray(t, float)
    above = np.clip(1.0 - np.maximum(t, 0.0) / EAR_LONG, 0.0, 1.0) ** EAR_BLUNT
    below = np.sqrt(np.clip(1.0 - (np.minimum(t, 0.0) / EAR_SINK) ** 2, 0.0, 1.0))
    return above * below


def arm_outline(values, end):
    curve = spline(np.array(ARM_AT) * ARM_LONG, values)

    def outline(t):
        t = np.asarray(t, float)
        above = np.clip(-t / ARM_CAP, 0.0, 1.0)
        beyond = np.clip((t - (ARM_LONG - end)) / end, 0.0, 1.0)
        return curve(t) * np.sqrt(np.clip(1 - above * above, 0.0, 1.0) * np.clip(1 - beyond * beyond, 0.0, 1.0))

    return outline


def hand_claws():
    """5 bold conical white claws fanned across the lower-distal paw rim (crisp in Front 3/4 and Profile)."""
    count, apart, long_, fine = HAND_CLAWS
    out = []
    for i in range(count):
        frac = i - 0.5 * (count - 1)  # -2 .. +2
        arch = -1.0 * (frac * frac)
        z0 = frac * apart + 1.5
        t0 = ARM_LONG - 7.6 + 0.45 * frac + arch
        x0 = -4.8
        out.append(((x0, t0, z0), (x0 - 7.2, t0 + long_, z0 * 1.12), 4.6, fine))
    return out


SOLIDS = {}


def shapes():
    if SOLIDS:
        return SOLIDS
    SOLIDS["head"] = Lathe(
        -HEAD_DOWN, HEAD_UP,
        lambda y: HEAD_RX * head_outline(y),
        lambda y: HEAD_FRONT * head_outline(y),
        lambda y: HEAD_BACK * head_outline(y),
        square=HEAD_SQUARE,
    )
    SOLIDS["ear"] = Lathe(
        -EAR_SINK, EAR_LONG,
        lambda t: EAR_WIDE * ear_outline(t),
        lambda t: EAR_DEEP * ear_outline(t),
    )
    SOLIDS["body"] = Lathe(
        BODY_AT[0], BODY_AT[-1],
        spline(BODY_AT, BODY_WIDE),
        spline(BODY_AT, BODY_FRONT),
        spline(BODY_AT, BODY_BACK),
    )
    SOLIDS["arm"] = Lathe(
        -ARM_CAP, ARM_LONG,
        arm_outline(ARM_THICK, ARM_END[0]),
        arm_outline(ARM_WIDE, ARM_END[1]),
    )
    return SOLIDS


(
    BODY_M, HEAD_M, EAR_M, ARM_M, HAND_CLAW_M, FOOT_M, CLAW_M, TOOTH_M, MOUTH_M, TONGUE_M,
    APPLE_M, STALK_M, LEAF_M, BOWL_M, BOWL_RIM_M, HEAP_M, ORAN_M, SITRUS_M,
) = range(18)
NOWHERE = F(1e5)


class Model:
    def __init__(self, pose):
        shapes()
        p = dict(BASE, **pose)
        self.pose = p
        s = p["squash"]
        stretch = np.diag([1 + 0.55 * s, 1 - s, 1 + 0.55 * s])
        tip = rz(-p["lean"]) @ rx(p["tip"])
        ground = Frame(ry(p["yaw"]), (p["x"], p["y"], p["z"])).then(tip, about=(0, p["pivot"], 0))
        root = ground.then(stretch)
        turn_ = np.linalg.inv(root.M) @ rz(-p["rock"]) @ root.M @ rz(-p["sway"]) @ rx(p["bow"]) @ ry(p["twist"])
        torso = root.then(turn_, t=(0, p["ride"], 0), about=HIP)
        breath = 1 + 0.035 * p["breath"]
        fat = p["plump"]
        self.body = torso.then(
            np.diag([breath * (1 + 0.45 * fat), 1 - 0.25 * fat, breath * (1 + 0.45 * fat)]),
            t=(0, -p["crouch"], 0),
            about=HIP,
        ).ready()
        upper = torso.then(t=(0, -p["crouch"], 0))
        hs = p["head_squash"]
        head = upper.then(ry(p["head_yaw"]) @ rz(-p["head_tilt"]) @ rx(p["head_nod"]), about=NECK)
        head = head.then(t=HEAD).then(np.diag([1 + 0.5 * hs, 1 - hs, 1 + 0.5 * hs]))
        self.head = head.ready()
        self.upper = upper
        self.gape = p["mouth"]

        self.ears = []
        for side, (out, back) in zip((-1, 1), p["ears"]):
            at = (side * EAR_ROOT[0], EAR_ROOT[1], EAR_ROOT[2])
            self.ears.append(self.head.then(rz(-side * (EAR_LEAN[0] + out)) @ rx(-(EAR_LEAN[1] + back)), t=at).ready())

        # Two crisp lower underbite fangs pointing up from the outer ends of the mouth line
        self.teeth = []
        for side in (-1, 1):
            def front(y):
                across = float(head_outline(y))
                return HEAD_FRONT * across * math.sqrt(max(0.0, 1.0 - (TOOTH[0] / max(HEAD_RX * across, 1e-6)) ** 2))
            yb = MOUTH_Y - 0.4 - 6.5 * self.gape
            yt = yb + TOOTH[2]
            self.teeth.append((
                (side * TOOTH[0], yb, front(yb) + 0.8),
                (side * (TOOTH[0] - 0.5), yt, front(yt) + 0.9),
                TOOTH[1],
                0.55,
            ))
        self.tooth_ball = (self.head.at((0.0, MOUTH_Y + 2.0, HEAD_FRONT * 0.82)), TOOTH[0] + TOOTH[2] + 0.45 * HEAD_FRONT)
        self.tooth_at = F(0.5 * (self.teeth[0][0][2] + self.teeth[0][1][2]))

        self.arms, self.bends, self.palms = [], [], []
        self.claws_hand = hand_claws()
        for side, key in ((-1, "arm_l"), (1, "arm_r")):
            raised, forward, across, bent, rolled = p[key]
            turn_a = ry(-side * across) @ rx(-(ARM_FORWARD + forward)) @ rz(side * (ARM_OUT + raised)) @ ry(-side * (ARM_ROLL + rolled))
            sh = (side * SHOULDER[0], SHOULDER[1], SHOULDER[2])
            frame = upper.then(turn_a @ np.diag([side, 1.0, 1.0]), t=sh).ready()
            self.arms.append(frame)
            bend = math.tan(math.radians(ARM_BENT + bent)) / ((1 - ELBOW) * ARM_LONG)
            self.bends.append(F(bend))
            self.palms.append(frame.at((-0.5 * ARM_THICK[3], -0.88 * ARM_LONG, bend * ((0.88 - ELBOW) * ARM_LONG) ** 2)))

        self.feet = []
        self.legs = []
        for side, (out, up, fwd, toes, splay) in zip((-1, 1), (p["foot_l"], p["foot_r"])):
            at = (side * (FOOT[0] + out), FOOT[1] + up, FOOT[2] + fwd)
            ff = ground.then(ry(side * (FOOT_OUT + splay)) @ rx(-toes), t=at).ready()
            self.feet.append(ff)
            # Only emit hip-to-heel thigh bridge when foot is lifted/tilted forward (sit/sleep/walk/jump)
            if abs(up) > 2.0 or abs(fwd) > 8.0 or abs(toes) > 8.0:
                hip_pt = self.body.at((side * LEG_HIP[0], LEG_HIP[1], LEG_HIP[2]))
                # Terminate inside the UPPER-BACK heel of the foot so it never pierces the sole pad!
                ankle_pt = ff.at((0.0, FOOT_UP + 10.0, -24.0))
                mid = 0.5 * (hip_pt + ankle_pt)
                reach = 0.5 * float(np.linalg.norm(ankle_pt - hip_pt)) + LEG_R[0] + 12.0
                self.legs.append((hip_pt, ankle_pt, ff, (mid, reach)))

        self.things = []
        for item in p.get("things", ()):
            kind_name, at_pt, size, turn_y, tilt_z = item[:5]
            tf = Frame(ry(turn_y) @ rz(tilt_z), at_pt).ready()
            self.things.append((kind_name, tf, float(size), (np.asarray(at_pt, float), float(size) * 1.9 + 10.0)))

        self.bare = False

        self.bounds = [
            (self.body.at((0, 112, 8)), 162.0 * (1 + abs(s) + abs(fat))),
            (self.head.at((0, 0, 0)), 84.0 * (1 + abs(hs))),
        ]
        self.ear_balls = [(e.at((0, EAR_LONG * 0.45, 0)), EAR_LONG * 0.75 + 12) for e in self.ears]
        self.arm_balls = [(a.at((0, -ARM_LONG * 0.52, 0)), ARM_LONG * 0.78 + 26) for a in self.arms]
        self.foot_balls = [(f.at((0, FOOT_UP, 6)), max(FOOT_R) + 22) for f in self.feet]
        self.bounds += self.ear_balls + self.arm_balls + self.foot_balls + [lg[3] for lg in self.legs] + [th[3] for th in self.things]

    def far(self, x, y, z, what=False):
        kind = np.zeros(x.shape, np.int8) if what else None

        bx, by, bz = self.body.local(x, y, z)
        best = SOLIDS["body"].far(bx, by, bz) * self.body.shrink
        if what:
            self.body_at = (bx, by, bz)
            kind[...] = BODY_M

        def take(d, m, soft=None):
            nonlocal best
            if what:
                if soft is None:
                    kind[d < best] = m
                else:
                    kind[d < best - F(0.15 * soft if isinstance(soft, (int, float)) else 0.0)] = m
            best = np.minimum(best, d) if soft is None else melt(best, d, soft)

        def close(ball, margin=0.0):
            centre, reach = ball
            dx, dy, dz = x - F(centre[0]), y - F(centre[1]), z - F(centre[2])
            return dx * dx + dy * dy + dz * dz < (np.maximum(best, 0) + F(reach + margin)) ** 2

        # Chubby teal hip-to-heel thighs (strictly clipped above the foot sole plane so soles stay 100% cream+brown!)
        for hip_pt, ankle_pt, ff, ball_ in self.legs:
            near = close(ball_, 6.0)
            if near.any():
                _, fy_leg, fz_leg = ff.local(x[near], y[near], z[near])
                leg_raw = rod(x[near], y[near], z[near], hip_pt, ankle_pt, LEG_R[0], LEG_R[1])
                # Never allow teal leg below upper-back heel (fy < FOOT_UP + 3 or fz > -6)
                sole_guard = np.maximum(F(FOOT_UP + 3.0) - fy_leg, fz_leg - F(-4.0)) * ff.shrink
                d = np.full(x.shape, NOWHERE)
                d[near] = np.maximum(leg_raw, sole_guard)
                best = melt(best, d, 10.0)

        hx, hy, hz = self.head.local(x, y, z)
        head_d = SOLIDS["head"].far(hx, hy, hz) * self.head.shrink
        if self.gape > 0.04:
            mw = F(16.0 + 9.0 * self.gape)
            mh = F(3.5 + 15.0 * self.gape)
            cavity = egg(hx, hy - F(MOUTH_Y - 1.5), hz - F(HEAD_FRONT * 0.92), mw, mh, F(25.0)) * self.head.shrink
            mouth_d = np.maximum(head_d, -cavity)
            if what:
                self.head_at = (hx, hy, hz)
                is_mouth = (-cavity > head_d) & (mouth_d < best)
                kind[mouth_d < best] = HEAD_M
                kind[is_mouth] = MOUTH_M
            best = melt(best, mouth_d, 4.8)
            tongue_d = egg(hx, hy - F(MOUTH_Y - 8.5), hz - F(HEAD_FRONT * 0.72), mw * F(0.75), F(7.5), F(16.0)) * self.head.shrink
            take(tongue_d, TONGUE_M)
        else:
            if what:
                self.head_at = (hx, hy, hz)
                kind[head_d < best] = HEAD_M
            best = melt(best, head_d, 4.8)

        near = close(self.tooth_ball)
        if near.any() and not self.bare and self.gape < 0.75:
            tx, ty, tz = self.head.local(x[near], y[near], z[near])
            d = np.full(x.shape, NOWHERE)
            flat = self.tooth_at + (tz - self.tooth_at) * F(TOOTH_FLAT)
            both = np.minimum(rod(tx, ty, flat, *self.teeth[0]), rod(tx, ty, flat, *self.teeth[1])) * F(1 / TOOTH_FLAT)
            d[near] = np.maximum(both, F(MOUTH_Y - 0.3 - 6.5 * self.gape) - ty) * self.head.shrink
            take(d, TOOTH_M)

        ears = np.full(x.shape, NOWHERE)
        for frame, ball_ in zip(self.ears, self.ear_balls):
            near = close(ball_, 8.0)
            if near.any():
                ex, ey, ez = frame.local(x[near], y[near], z[near])
                ears[near] = np.minimum(ears[near], SOLIDS["ear"].far(ex, ey, ez) * frame.shrink)
        if what:
            kind[ears < best] = EAR_M
        best = melt(best, ears, 7.5)

        arms = np.full(x.shape, NOWHERE)
        hclaws = np.full(x.shape, NOWHERE)
        join = np.full(x.shape, F(1.5))
        for frame, ball_, bend in zip(self.arms, self.arm_balls, self.bends):
            near = close(ball_, 12.0)
            if not near.any():
                continue
            ax, ay, az = frame.local(x[near], y[near], z[near])
            t = -ay
            ax_c = ax + F(ARM_CURVE_IN) * np.maximum(t, 0.0) ** 2
            az_c = az - bend * np.maximum(t - F(ELBOW * ARM_LONG), 0.0) ** 2 if bend else az
            d = SOLIDS["arm"].far(ax_c, t, az_c) * frame.shrink * F(0.95)
            arms[near] = np.minimum(arms[near], d)
            if not self.bare:
                cd = np.full(ax.shape, NOWHERE)
                for root, tip, thick, fine in self.claws_hand:
                    cd = np.minimum(cd, rod(ax_c * F(1.25), t, az_c, root, tip, thick, fine) * F(1 / 1.25))
                hclaws[near] = np.minimum(hclaws[near], cd * frame.shrink)
            join[near] = np.maximum(join[near], F(1.5) + F(ARM_JOIN - 1.5) * (1 - glide(t / F(0.34 * ARM_LONG))))
        if what:
            kind[arms < best] = ARM_M
        best = melt(best, arms, join)
        if not self.bare:
            take(hclaws, HAND_CLAW_M)

        for idx, (foot, ball_) in enumerate(zip(self.feet, self.foot_balls)):
            near = close(ball_)
            if not near.any():
                continue
            fx, fy, fz = foot.local(x[near], y[near], z[near])
            d = np.full(x.shape, NOWHERE)
            # Plump 3D cushion paw with flat-ish bottom at fy=0 so standing feet stay bright cream
            d[near] = np.maximum(cushion(fx, fy - F(FOOT_UP), fz, FOOT_R[0], FOOT_R[1], FOOT_UP + 2.0, FOOT_R[2]), -fy) * foot.shrink
            if what and not hasattr(self, "foot_local"):
                self.foot_local = {}
            if what:
                self.foot_local[idx] = (near, fx, fy, fz)
                # Give FOOT_M clean material priority (+1.5 margin) so leg/belly teal never bleeds through the sole
                kind[d < best + F(1.5)] = FOOT_M
            best = melt(best, d, 2.5)
            if not self.bare:
                cx = fx - F(CLAW[0]) * np.clip(np.round(fx / F(CLAW[0])), -1, 1)
                cd = np.full(x.shape, NOWHERE)
                cd[near] = np.maximum(rod(cx, fy, fz, (0, CLAW[5], CLAW[3]), (0, CLAW[2] + 0.8, CLAW[4]), CLAW[1], CLAW[2]), -fy) * foot.shrink
                take(cd, CLAW_M)

        # Optional 3D food props (apples, berry bowl, berries)
        for kind_name, tf, size, ball_ in self.things:
            near = close(ball_, 6.0)
            if not near.any():
                continue
            px, py, pz = tf.local(x[near], y[near], z[near])
            s = F(size)
            if kind_name == "apple":
                d = np.full(x.shape, NOWHERE)
                dent = F(0.22) * s * np.exp(-(px * px + pz * pz) / (F(0.18) * s * s)) * (py > 0)
                d[near] = (egg(px, py + dent, pz, s, s * F(0.92), s) - F(0.02) * s) * tf.shrink
                take(d, APPLE_M)
                if not self.bare:
                    sd = np.full(x.shape, NOWHERE)
                    sd[near] = rod(px, py, pz, (0, 0.72 * size, 0), (0.14 * size, 1.22 * size, 0), 0.10 * size, 0.07 * size) * tf.shrink
                    take(sd, STALK_M)
                    ld = np.full(x.shape, NOWHERE)
                    ld[near] = egg(px - F(0.34 * size), py - F(1.02 * size), pz, F(0.30 * size), F(0.10 * size), F(0.16 * size)) * tf.shrink
                    take(ld, LEAF_M)
            elif kind_name == "bowl":
                d = np.full(x.shape, NOWHERE)
                outer = egg(px, py - s * F(0.55), pz, s, s * F(0.65), s)
                cut = py - s * F(0.55)
                inner = egg(px, py - s * F(0.62), pz, s * F(0.86), s * F(0.55), s * F(0.86))
                d[near] = np.maximum(np.maximum(outer, cut), -inner) * tf.shrink
                take(d, BOWL_M)
                rd = np.full(x.shape, NOWHERE)
                r_ring = np.sqrt(px * px + pz * pz) - s * F(0.94)
                rd[near] = (np.sqrt(r_ring * r_ring + (py - s * F(0.53)) ** 2) - s * F(0.085)) * tf.shrink
                take(rd, BOWL_RIM_M)
            elif kind_name == "heap":
                d = np.full(x.shape, NOWHERE)
                d[near] = np.maximum(egg(px, py, pz, s * F(0.84), s * F(0.46), s * F(0.84)), -py) * tf.shrink
                take(d, HEAP_M)
            elif kind_name in ("oran", "sitrus"):
                d = np.full(x.shape, NOWHERE)
                d[near] = egg(px, py, pz, s, s * F(1.08 if kind_name == "sitrus" else 0.96), s) * tf.shrink
                take(d, SITRUS_M if kind_name == "sitrus" else ORAN_M)

        return (best, kind) if what else best


BASE = dict(
    x=0.0, y=0.0, z=0.0,
    yaw=0.0,
    lean=0.0, tip=0.0, pivot=0.0,
    squash=0.0,
    sway=0.0, bow=0.0, twist=0.0,
    rock=0.0,
    crouch=0.0,
    ride=0.0,
    breath=0.0, plump=0.0,
    head_yaw=0.0, head_nod=0.0, head_tilt=0.0,
    head_squash=0.0,
    mouth=0.0,
    eye_curve=0.05,
    ears=((0.0, 0.0), (0.0, 0.0)),
    arm_l=(0.0, 0.0, 0.0, 0.0, 0.0),
    arm_r=(0.0, 0.0, 0.0, 0.0, 0.0),
    foot_l=(0.0, 0.0, 0.0, 0.0, 0.0),
    foot_r=(0.0, 0.0, 0.0, 0.0, 0.0),
    things=(),
    fx=(),
    flash=0.0,
)


# ---------------------------------------------------------------- camera & painting
class Eye:
    def __init__(self, up=None, far=None, down=None):
        up = CAM_UP if up is None else up
        far = CAM_FAR if far is None else far
        down = CAM_DOWN if down is None else down
        a = math.radians(down)
        self.at = np.array([0.0, up, far])
        self.ahead = np.array([0.0, -math.sin(a), -math.cos(a)])
        self.across = np.array([1.0, 0.0, 0.0])
        self.above = np.array([0.0, math.cos(a), -math.sin(a)])
        self.far = far
        self.floor = self.flat((0.0, 0.0, FOOT[2] + FOOT_R[2]))[:2]

    def flat(self, point):
        v = np.asarray(point, float) - self.at
        deep = v @ self.ahead
        return self.far * (v @ self.across) / deep, self.far * (v @ self.above) / deep, deep

    def seen(self, point):
        x, y, deep = self.flat(point)
        return x - self.floor[0], y - self.floor[1], deep

    def lines(self, sx, sy):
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
    def __init__(self, n):
        self.lit, self.mid, self.dark = (np.zeros((n, 3), np.float32) for _ in range(3))
        self.rim, self.ink = np.zeros(n, np.float32), np.zeros(n, np.float32)

    def stops(self, colours):
        lit, dark = colours[0], colours[1]
        return lit, (colours[2] if len(colours) > 2 else dark + (lit - dark) * F(0.48)), dark

    def fill(self, where, colours, rim=0.0):
        self.lit[where], self.mid[where], self.dark[where] = self.stops(colours)
        self.rim[where] = rim

    def lay(self, amount, colours, rim=0.0, ink=0.0):
        if isinstance(colours, np.ndarray):
            colours, ink = (colours, colours), 1.0
        a = amount[:, None]
        for mine, theirs in zip((self.lit, self.mid, self.dark), self.stops(colours)):
            mine += (theirs - mine) * a
        self.rim += (rim - self.rim) * amount
        self.ink += (ink - self.ink) * amount


def paint(model, x, y, z):
    model.foot_local = {}
    _, kind = model.far(x, y, z, what=True)
    n = len(x)
    coat = Coat(n)
    deep = np.ones(n, np.float32)

    coat.fill((kind == BODY_M) | (kind == HEAD_M) | (kind == EAR_M), TEAL, 0.95)
    coat.fill(kind == ARM_M, TEAL, 0.65)
    coat.fill(kind == FOOT_M, FOOT_CREAM, 0.30)
    coat.fill((kind == CLAW_M) | (kind == HAND_CLAW_M), CLAW_WHITE, 0.30)
    coat.fill(kind == TOOTH_M, WHITE, 0.30)
    coat.fill(kind == MOUTH_M, MOUTH)
    coat.fill(kind == TONGUE_M, TONGUE)
    coat.fill(kind == APPLE_M, RED, 0.65)
    coat.fill(kind == STALK_M, STALK)
    coat.fill(kind == LEAF_M, LEAF, 0.45)
    coat.fill(kind == BOWL_M, BOWL, 0.60)
    coat.fill(kind == BOWL_RIM_M, BOWL_RIM, 0.55)
    coat.fill(kind == HEAP_M, HEAP, 0.35)
    coat.fill(kind == ORAN_M, ORAN, 0.60)
    coat.fill(kind == SITRUS_M, SITRUS, 0.60)

    amount = np.zeros(n, np.float32)

    def edge(inside, soft):
        return glide(inside / F(soft) + F(0.5))

    def lay(where, a, colours, rim=0.0):
        amount[:] = 0
        amount[where] = a
        coat.lay(amount, colours, rim)

    # Cream belly patch: strictly gated to BODY_M front, wide under chin, plush dark-teal flanks & underbelly
    bx, by, bz = model.body_at
    on_belly = (kind == BODY_M) & (bz > 2.0)
    if on_belly.any():
        by_v = by[on_belly]
        lower = np.maximum(F(118.0) - by_v, F(0.0)) / F(74.0)
        upper_t = np.clip((by_v - F(115.0)) / F(82.0), F(0.0), F(1.0))
        phi = np.arctan2(np.abs(bx[on_belly]), np.maximum(bz[on_belly] + F(6.0), F(1e-3)))
        phi_max = F(0.76) - F(0.11) * upper_t
        r_low = (np.abs(phi / np.maximum(phi_max, F(0.2))) ** F(2.25) + lower ** F(2.25)) ** F(1.0 / 2.25)
        top_cut = (F(214.0) - by_v) / F(18.0)
        patch_d = np.minimum((F(1.0) - r_low) * F(76.0), top_cut * F(18.0))
        lay(on_belly, edge(patch_d, SOFT), CREAM, 0.12)

    # Warm-brown oval sole pads STRICTLY on the bottom sole plane (fy < 2.2), zero bleed onto standing foot sides!
    for idx, (near, fx, fy, fz) in model.foot_local.items():
        sole_mask = (kind[near] == FOOT_M) & (fy < 2.2)
        if sole_mask.any():
            r_pad = np.sqrt((fx[sole_mask] / F(21.5)) ** 2 + ((fz[sole_mask] - F(1.5)) / F(26.0)) ** 2)
            under_fade = edge(F(1.4) - fy[sole_mask], 1.2)
            full_where = np.zeros(n, bool)
            idxs = np.nonzero(near)[0][sole_mask]
            full_where[idxs] = True
            lay(full_where, edge((1 - r_pad) * F(18.0), 1.5) * under_fade, PAD_BROWN, 0.10)

    # 3D-hooded cream face mask with iconic V-shaped widow's peak (clean side-cheek wrap at 90/270 deg)
    hx, hy, hz = model.head_at
    on_face = (kind == HEAD_M) & (hz > 6.0)
    if on_face.any():
        fx_, fy_, fz_ = hx[on_face], hy[on_face], hz[on_face]
        oval = 1.0 - np.sqrt((fx_ / F(FACE_RX)) ** 2 + ((fy_ - F(FACE_Y)) / F(FACE_RY)) ** 2)
        oval_dist = oval * F(min(FACE_RX, FACE_RY))
        # Curved 3D hood line in Z: sits forward at temples/brows and wraps smoothly back under plump jowls
        hood_z = F(19.5) + F(0.14) * fy_ + F(0.0022) * (fy_ + F(12.0)) ** 2
        hood_dist = fz_ - hood_z
        abs_x = np.abs(fx_)
        v_line = F(PEAK_TIP) + F(PEAK_SLOPE) * abs_x
        arch_cap = F(PEAK_TOP) - F(0.0115) * (abs_x - F(24.5)) ** 2
        peak_curve = np.minimum(v_line, arch_cap)
        peak_dist = peak_curve - fy_
        face_inside = np.minimum(np.minimum(oval_dist, peak_dist), hood_dist)
        lay(on_face, edge(face_inside, 1.4), CREAM, 0.12)

        # Crisp calm closed/arched eyes
        ec = F(model.pose["eye_curve"])
        for side in (-1, 1):
            ex = fx_ - F(side * EYE[0])
            ey = fy_ - F(EYE[1])
            u = ex / F(EYE_W)
            arch = ec * F(5.5) * (1.0 - u * u)
            dist_line = np.abs(ey - arch)
            in_span = edge((F(1.0) - np.abs(u)) * F(EYE_W), 1.5)
            eye_alpha = edge(F(EYE_THICK) - dist_line, 0.52) * in_span * edge(face_inside - F(2.0), 1.5)
            lay(on_face, eye_alpha, LINE)

        # Crisp mouth seam behind the two white lower underbite fangs
        if model.gape < 0.08:
            u_m = fx_ / F(MOUTH_W)
            smile_y = F(MOUTH_Y) + F(0.80) * (u_m * u_m)
            in_m = edge((F(1.0) - np.abs(u_m)) * F(MOUTH_W), 1.4)
            smile_alpha = edge(F(0.95) - np.abs(fy_ - smile_y), 0.50) * in_m * edge(face_inside - F(2.0), 1.5)
            lay(on_face, smile_alpha, LINE)

    inside_m = (kind == MOUTH_M) | (kind == TONGUE_M)
    if inside_m.any():
        deep[inside_m] = np.clip(0.45 + 0.55 * (hz[inside_m] - 20.0) / 40.0, 0.35, 1.0)

    return coat, deep, kind


class Sheet:
    def __init__(self, left, top, per, wide, high):
        self.left, self.top, self.per, self.wide, self.high = left, top, per, wide, high

    def places(self, rows, cols, step=1):
        return (
            self.left + (cols.astype(np.float32) + 0.5) * F(step / self.per),
            self.top - (rows.astype(np.float32) + 0.5) * F(step / self.per),
        )


def meet(model, view, sheet):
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
        big = r * view.far / (deep - r) * 1.04 + 1 / per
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
        live = np.arange(len(dx))
        hit = np.zeros(len(dx), bool)
        for step in range(most + 76):
            tl = t[live]
            d = model.far(ex + dx[live] * tl, ey + dy[live] * tl, ez + dz[live] * tl)
            reach = tl * cone if cone else fine
            on = d < reach
            hit[live[on]] = True
            go = ~on
            t[live[go]] = tl[go] + np.maximum(d[go], fine * F(0.5)) * F(0.90)
            live = live[go]
            live = live[t[live] < far_]
            if not len(live) or (cone and step >= most):
                break
        hit[live] = True
        return hit

    fine = F(0.50 / sheet.per)
    rows, cols = np.nonzero(todo)
    lines = view.lines(*sheet.places(rows, cols, block))
    t = np.full(len(rows), F(max(near, 1.0)))
    cone = F(0.76 * block / sheet.per / view.far * 1.08)
    found = walk(*lines, t, cone, 56)
    start = np.zeros((high, wide), np.float32)
    start[rows[found], cols[found]] = np.maximum(t[found] * (1 - 1.5 * cone), max(near, 1.0))
    start = np.repeat(np.repeat(start, block, axis=0), block, axis=1)[:sheet.high, :sheet.wide]
    rows, cols = np.nonzero(start)
    lines = view.lines(*sheet.places(rows, cols))
    t = start[rows, cols]
    hit = walk(*lines, t, None, 54)
    return rows[hit], cols[hit], tuple(v[hit] for v in lines), t[hit]


def shade(coat, right, up, facing, towards, open_, sun):
    """Studio 3D plush shading: sculptural key light, warm rosy shadow ramp, directional upper-left golden rim."""
    lit = glide((towards - TURN[0]) / (TURN[1] - TURN[0])) * (TURN[2] + (1 - TURN[2]) * np.clip(towards, 0.0, 1.0))
    lit = lit * glide((open_ - SHUT_IN[0]) / (SHUT_IN[1] - SHUT_IN[0])) * sun
    lit = np.clip(lit, 0.0, 1.0)[:, None]
    colour = np.where(
        lit < 0.48,
        coat.dark + (coat.mid - coat.dark) * (lit / F(0.48)),
        coat.mid + (coat.lit - coat.mid) * ((lit - F(0.48)) / F(0.52)),
    )
    colour = colour + (coat.lit - colour) * coat.ink[:, None]

    # Soft warm-rosy occlusion tint in tight creases (under chin, armpits, ankle-belly contact)
    tight = glide(open_ / F(CREASE_FROM))[:, None]
    ct = np.array(CREASE_TINT, np.float32)
    colour = colour * (ct + (1 - ct) * tight)

    # Directional upper-left sunlight rim (screen-blended, zero yellow shoulder bleed on non-rim sides)
    flat = np.maximum(np.sqrt(right * right + up * up), F(1e-6))
    away = 1.0 - facing
    dir_ul = (right * F(RIM_WAY[0]) + up * F(RIM_WAY[1])) / flat
    seen_ = glide((open_ - F(0.32)) / F(0.32)) * coat.rim * (1.0 - coat.ink)
    warm_rim = (
        F(0.62)
        * glide((away - F(0.62)) / F(0.18))
        * glide((dir_ul - F(0.35)) / F(0.45))
        * glide((up - F(0.25)) / F(0.45))
        * seen_
    )
    colour = 1.0 - (1.0 - colour) * (1.0 - RIM_LIGHT * warm_rim[:, None])

    # Subtle cool sky bounce on opposite lower-right grazing teal edges
    dir_cr = (right * F(COOL_RIM_WAY[0]) + up * F(COOL_RIM_WAY[1])) / flat
    cool_rim = F(0.16) * glide((away - F(0.60)) / F(0.24)) * glide((dir_cr - F(0.30)) / F(0.50)) * seen_
    colour = 1.0 - (1.0 - colour) * (1.0 - COOL_RIM_LIGHT * cool_rim[:, None])

    # Soft velvety highlight sheen on key-lit upper surfaces
    velvet = glide((towards - F(0.58)) / F(0.42)) * glide((up - F(0.15)) / F(0.65)) * (1.0 - coat.ink) * F(0.04)
    colour = np.clip(colour + velvet[:, None], 0.0, 1.0)

    # Subtle grazing edge darkening keeps cream paws/claws/fangs crisp against bright desktop wallpapers
    edge_dark = 1.0 - (1.0 - F(OUTLINE[1])) * glide((F(OUTLINE[0]) - facing) / F(0.06) + F(0.5)) * (1.0 - warm_rim) * (1.0 - coat.ink)
    return np.clip(colour * edge_dark[:, None], 0.0, 1.0)


def evened(values, pixel, times):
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
    ss = ss or SS
    view = view or eye()
    sheet = Sheet(X0, Y1, OUT * ss, W * ss, H * ss)
    model = Model(pose)
    rows, cols, (dx, dy, dz), t = meet(model, view, sheet)
    if len(rows) == 0:
        return np.zeros((H, W, 4), np.float32)
    px, py, pz = F(view.at[0]) + dx * t, F(view.at[1]) + dy * t, F(view.at[2]) + dz * t

    e = F(0.48)
    n = np.zeros((len(px), 3), np.float32)
    for kx, ky, kz in ((1, -1, -1), (-1, -1, 1), (-1, 1, -1), (1, 1, 1)):
        d = model.far(px + e * kx, py + e * ky, pz + e * kz)
        n += d[:, None] * np.array([kx, ky, kz], np.float32)
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-6)
    nx, ny, nz = n[:, 0], n[:, 1], n[:, 2]
    facing = np.clip(-(nx * dx + ny * dy + nz * dz), 0.0, 1.0)
    light = np.asarray(LIGHT) / np.linalg.norm(LIGHT)
    lx, ly, lz = (F(v) for v in view.across * light[0] + view.above * light[1] - view.ahead * light[2])
    towards = nx * lx + ny * ly + nz * lz
    scr_right = nx * F(view.across[0]) + ny * F(view.across[1]) + nz * F(view.across[2])
    scr_up = nx * F(view.above[0]) + ny * F(view.above[1]) + nz * F(view.above[2])

    pixel = (rows // ss) * W + cols // ss
    off = (rows % ss - (ss - 1) / 2) ** 2 + (cols % ss - (ss - 1) / 2) ** 2
    order = np.lexsort((off, pixel))
    first = order[np.concatenate([[True], pixel[order][1:] != pixel[order][:-1]])]
    which = np.searchsorted(pixel[first], pixel)
    qx, qy, qz, mx, my, mz = px[first], py[first], pz[first], nx[first], ny[first], nz[first]

    hollow = np.zeros(len(first), np.float32)
    model.bare = True
    for reach, weight in ((2.5, 0.25), (6.5, 0.35), (18.0, 0.50)):
        d = model.far(qx + mx * F(reach), qy + my * F(reach), qz + mz * F(reach))
        hollow += F(weight) * np.clip(1 - d / F(reach), 0.0, 1.0)
    open_ = evened(1 - np.clip(hollow, 0.0, 1.0), pixel[first], 1)[which]

    sun = np.ones(len(first), np.float32)
    lit_ = np.nonzero(towards[first] > TURN[0])[0]
    sx_, sy_, sz_ = qx[lit_] + mx[lit_] * F(1.4), qy[lit_] + my[lit_] * F(1.4), qz[lit_] + mz[lit_] * F(1.4)
    along = np.full(len(lit_), F(6.0))
    shade_ = np.ones(len(lit_), np.float32)
    before = np.full(len(lit_), F(1e3))
    for _ in range(14):
        d = model.far(sx_ + lx * along, sy_ + ly * along, sz_ + lz * along)
        d = np.maximum(d, 0.0)
        back = np.minimum(d * d / (2 * np.maximum(before, F(1e-3))), F(0.6) * d)
        near = np.sqrt(np.maximum(d * d - back * back, 0.0))
        shade_ = np.minimum(shade_, F(5.0) * near / np.maximum(along - back, F(1e-3)))
        before = d
        along = along + np.clip(d, 2.2, 18.0)
    model.bare = False
    sun[lit_] = np.clip(shade_, 0.0, 1.0)
    sun = evened(sun, pixel[first], 2)[which]

    coat, deep, hit_kind = paint(model, px, py, pz)
    # Sky/floor bounce keeps the upper tops of standing cream feet & claws bright like studio reference
    foot_top = ((hit_kind == FOOT_M) | (hit_kind == CLAW_M)) & (ny > 0.10)
    sun_eff = F(1 - SHADOW) + F(SHADOW) * glide(sun)
    if foot_top.any():
        lift_sun = glide((ny[foot_top] - F(0.10)) / F(0.45))
        sun_eff = sun_eff.copy()
        sun_eff[foot_top] = np.maximum(sun_eff[foot_top], F(0.76) + F(0.20) * lift_sun)
        open_ = open_.copy()
        open_[foot_top] = np.maximum(open_[foot_top], F(0.62) + F(0.22) * lift_sun)
    colour = shade(coat, scr_right, scr_up, facing, towards, open_, sun_eff)
    colour *= deep[:, None]
    flash = model.pose["flash"]
    if flash:
        colour += (1 - colour) * F(flash)

    out = np.zeros((H * ss, W * ss, 4), np.float32)
    out[rows, cols, :3] = np.clip(colour, 0.0, 1.0)
    out[rows, cols, 3] = 1.0
    img = out.reshape(H, ss, W, ss, 4).mean(axis=(1, 3))
    return effects(img, model)


def to_image(img):
    a = img[..., 3:]
    rgb_ = np.where(a > 1e-4, img[..., :3] / np.maximum(a, 1e-4), 0)
    return Image.fromarray((np.dstack([np.clip(rgb_, 0, 1), np.clip(a, 0, 1)]) * 255 + 0.5).astype(np.uint8), "RGBA")


# ---------------------------------------------------------------- flat 2D VFX
def solid(d):
    return np.clip(d * OUT + 0.5, 0.0, 1.0)


def turned(u, v, deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return u * c + v * s, -u * s + v * c


def stamp(img, x, y, reach, shade_fn, alpha=1.0, back=False):
    x0, x1 = max(0, int((x - reach - X0) * OUT)), min(W, int((x + reach - X0) * OUT) + 2)
    y0, y1 = max(0, int((Y1 - y - reach) * OUT)), min(H, int((Y1 - y + reach) * OUT) + 2)
    if x0 >= x1 or y0 >= y1 or alpha <= 0.003:
        return
    u = (X0 + (np.arange(x0, x1, dtype=np.float32) + 0.5) / OUT - x)[None, :]
    v = (Y1 - (np.arange(y0, y1, dtype=np.float32) + 0.5) / OUT - y)[:, None]
    colour, cover = shade_fn(u + 0 * v, v + 0 * u)
    cover = np.clip(cover, 0.0, 1.0) * F(alpha)
    piece = np.dstack([np.broadcast_to(colour, cover.shape + (3,)) * cover[..., None], cover])
    part = img[y0:y1, x0:x1]
    part[...] = part + piece * (1 - part[..., 3:]) if back else piece + part * (1 - piece[..., 3:])


def star_(size, rot=0.0):
    def shade_fn(u, v):
        a, b = turned(u, v, rot)
        r = np.hypot(a, b) / size
        body = solid((1 - ((np.abs(a) / size) ** 0.6 + (np.abs(b) / size) ** 0.6)) * size * 0.45)
        colour = SPARK + (SPARK_LIGHT - SPARK) * np.clip(1.5 - 2.4 * r, 0, 1)[..., None]
        colour = colour + (1 - colour) * np.clip(1 - r / 0.28, 0, 1)[..., None]
        halo = 0.38 * np.exp(-(r / 0.55) ** 2)
        return np.where(body[..., None] > 0.4, colour, SPARK_LIGHT), np.maximum(body, halo)
    return shade_fn


def glow_(size):
    def shade_fn(u, v):
        r = np.hypot(u, v) / size
        colour = SPARK_LIGHT + (1 - SPARK_LIGHT) * np.clip(1 - r / 0.35, 0, 1)[..., None]
        return colour, 0.85 * np.exp(-(r / 0.42) ** 2) * np.clip(1.7 - 1.7 * r, 0, 1)
    return shade_fn


def bubble_(size):
    def shade_fn(u, v):
        r = np.hypot(u, v) / size
        disc = solid((1 - r) * size)
        glint = np.exp(-(((u + 0.38 * size) / (0.20 * size)) ** 2 + ((v - 0.40 * size) / (0.13 * size)) ** 2))
        glint = glint + 0.55 * np.exp(-(((u - 0.44 * size) / (0.10 * size)) ** 2 + ((v + 0.40 * size) / (0.07 * size)) ** 2))
        colour = BUBBLE + (1 - BUBBLE) * np.clip(glint + 0.3 * r ** 5, 0, 1)[..., None]
        return colour, np.maximum(disc * (0.22 + 0.58 * r ** 5), np.clip(glint, 0, 1) * 0.95 * disc)
    return shade_fn


def pop_(size, open_=0.0):
    def shade_fn(u, v):
        r = np.hypot(u, v)
        ring = solid(1.8 - np.abs(r - size * (1 + 0.55 * open_)))
        a = (np.arctan2(v, u) / (2 * np.pi) * 8) % 1.0 - 0.5
        piece = solid((0.5 * (1 - 0.7 * open_) - np.abs(a)) * r * (2 * np.pi / 8))
        return BUBBLE + (1 - BUBBLE) * F(0.5), ring * piece
    return shade_fn


def dust_(size):
    def shade_fn(u, v):
        cover = np.zeros_like(u)
        light = np.zeros_like(u)
        for cx, cy, r in ((0, -0.05, 0.45), (-0.4, -0.16, 0.32), (0.4, -0.14, 0.34), (-0.1, 0.22, 0.32), (0.26, 0.14, 0.27)):
            d = np.hypot(u / size - cx, v / size - cy) / r
            a = np.clip((1 - d) * 3.2, 0, 1)
            light = np.where(a > cover, np.clip(0.6 + 0.5 * (v / size - cy) / r, 0, 1), light)
            cover = np.maximum(cover, a)
        return DUST * (0.74 + 0.26 * light)[..., None], cover * 0.88
    return shade_fn


def pom_(size, rot=0.0):
    def shade_fn(u, v):
        cover = np.zeros_like(u)
        for k in range(8):
            a, b = turned(u, v, rot + 45.0 * k)
            t = np.clip((a - 0.42 * size) / (0.58 * size), 0.02, 0.98)
            wide = (0.15 if k % 2 == 0 else 0.10) * size * np.sin(np.pi * t) ** 0.6
            cover = np.maximum(cover, solid(wide - np.abs(b)) * (a > 0.42 * size) * (a < size))
        r = np.hypot(u, v) / size
        return SPARK + (SPARK_LIGHT - SPARK) * np.clip(1.7 - 1.5 * r, 0, 1)[..., None], cover
    return shade_fn


def crumb_(size, rot=0.0, tint="apple"):
    colour = {"apple": RED[0], "flesh": WHITE[0], "oran": ORAN[0], "sitrus": SITRUS[0], "heap": HEAP[0]}.get(tint, WHITE[0])

    def shade_fn(u, v):
        a, b = turned(u, v, rot)
        return colour, solid(size - np.hypot(a * 0.85, b * 1.25))
    return shade_fn


def whiff_(size, rot=0.0, wave=0.0):
    def shade_fn(u, v):
        a, b = turned(u, v, rot)
        along = np.clip(a / size, -1.0, 1.0)
        mid = 0.24 * size * np.sin(2 * np.pi * (0.75 * along + wave))
        thick = 0.11 * size * (1 - along * along) ** 0.7
        return WHIFF, 0.8 * np.clip((thick - np.abs(b - mid)) * OUT * 0.5 + 0.5, 0.0, 1.0) * (np.abs(a) < size)
    return shade_fn


FLAT = dict(star=star_, glow=glow_, bubble=bubble_, pop=pop_, dust=dust_, pom=pom_, crumb=crumb_, whiff=whiff_)


def effects(img, model):
    for name, x, y, opts in model.pose["fx"]:
        opts = dict(opts)
        alpha, back, size = opts.pop("alpha", 1.0), opts.pop("back", False), opts.pop("size", 12.0)
        if size > 0.2 and name in FLAT:
            stamp(img, x, y, size * (2.0 if name == "pop" else 1.3) + 2, FLAT[name](size, **opts), alpha, back)
    return img


# ---------------------------------------------------------------- springs & floor grounding
def low_points(model):
    pts = []
    for foot in model.feet:
        for a in np.linspace(0, 2 * math.pi, 14, endpoint=False):
            pts.append(foot.at((FOOT_R[0] * math.cos(a), 0.0, FOOT_R[2] * math.sin(a))))
            pts.append(foot.at((FOOT_R[0] * 0.75 * math.cos(a), FOOT_UP + FOOT_R[1], FOOT_R[2] * 0.75 * math.sin(a))))
        pts += [foot.at((c, 1.2, CLAW[4] + CLAW[2])) for c in (-CLAW[0], 0.0, CLAW[0])]
    for a in np.linspace(0, 2 * math.pi, 10, endpoint=False):
        pts.append(model.body.at((BODY_WIDE[0] * math.cos(a), BODY_AT[0], BODY_FRONT[0] * math.sin(a))))
        pts.append(model.head.at((HEAD_RX * 0.85 * math.cos(a), HEAD_UP * 0.85, HEAD_FRONT * 0.85 * math.sin(a))))
    for ear in model.ears:
        pts.append(ear.at((0.0, EAR_LONG, 0.0)))
    return pts


def stand(pose):
    view = eye()
    dy = 0.0
    q = dict(pose, y=0.0, ride=0.0)
    for _ in range(3):
        _, low, deep = min((view.seen(p) for p in low_points(Model(q))), key=lambda v: v[1])
        if abs(low) < 0.05:
            break
        step = -low * deep / view.far
        q["y"] += step
        dy += step
    q["y"] = round(q["y"], 2) + pose.get("y", 0.0)
    if q.get("things"):
        moved = []
        for item in q["things"]:
            kind_name, (tx, ty, tz), size, turn_y, tilt_z = item[:5]
            moved.append((kind_name, (tx, ty + dy + pose.get("y", 0.0), tz), size, turn_y, tilt_z))
        q["things"] = tuple(moved)
    if q.get("fx"):
        _, sy0, _ = view.seen((0.0, 0.0, 0.0))
        _, sy1, _ = view.seen((0.0, dy + pose.get("y", 0.0), 0.0))
        dsy = sy1 - sy0
        q["fx"] = tuple(
            (name, fx_x, fx_y + (0.0 if opts.get("fixed") else dsy), {k: v for k, v in opts.items() if k != "fixed"})
            for name, fx_x, fx_y, opts in q["fx"]
        )
    return q


def neat(pose):
    """Quantize pose floats so identical hold frames deduplicate cleanly into variable WebP durations."""
    def clean(v):
        if isinstance(v, float):
            return round(v, 2)
        if isinstance(v, (list, tuple)):
            return tuple(clean(x) for x in v)
        if isinstance(v, dict):
            return tuple(sorted((k, clean(val)) for k, val in v.items()))
        return v
    return tuple(sorted((k, clean(val)) for k, val in pose.items()))


def springs(poses, fps, loop):
    n = len(poses)
    if n < 3:
        return poses
    models = [Model(p) for p in poses]

    def pull(points, frames):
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

    head = pull([m.head.at((0, HEAD_UP, 0)) for m in models], [m.head for m in models])
    chest = pull([m.upper.at((0, SHOULDER[1], 0)) for m in models], [m.upper for m in models])
    sub = 6
    dt = 1.0 / (fps * sub)

    def run(drive, freq, damp, give, most):
        drive = np.clip(drive, -2000.0, 2000.0)
        w = 2 * math.pi * freq
        x = v = 0.0
        out = np.zeros(n)
        for _ in range(3 if loop else 1):
            for i in range(n):
                for _ in range(sub):
                    v += (-w * w * x - 2 * damp * w * v - give * w * w * drive[i]) * dt
                    x += v * dt
                out[i] = x
        return np.clip(out, -most, most)

    ear_x = run(head[:, 0], 3.8, 0.32, 0.0018, 7)
    ear_y = run(head[:, 1], 4.0, 0.34, 0.0014, 5)
    arm_y = run(chest[:, 1], 2.4, 0.34, 0.0030, 14)
    arm_z = run(chest[:, 2], 2.2, 0.34, 0.0024, 10)

    done = []
    for i, p in enumerate(poses):
        q = dict(p)
        still = p.pop("still", 0.0) if "still" in q else 0.0
        q.pop("still", None)
        k_s = 1.0 - still
        (lo, lb), (ro, rb) = p.get("ears", ((0.0, 0.0), (0.0, 0.0)))
        q["ears"] = ((round(lo - (ear_x[i] + ear_y[i]) * k_s, 2), lb), (round(ro + (ear_x[i] - ear_y[i]) * k_s, 2), rb))
        for key in ("arm_l", "arm_r"):
            a = p.get(key, (0.0, 0.0, 0.0, 0.0, 0.0))
            free = (1 - min(1.0, (abs(a[1]) + abs(a[2])) / 60.0)) * k_s
            q[key] = (round(a[0] + arm_y[i] * free, 2), round(a[1] - arm_z[i] * free, 2)) + tuple(a[2:])
        done.append(q)
    return done


# ---------------------------------------------------------------- timing helpers
def bump(t, start, length):
    u = (t - start) / length
    return math.sin(math.pi * u) ** 2 if 0 <= u <= 1 else 0.0


def ramp(t, start, length):
    u = min(1.0, max(0.0, (t - start) / length))
    return u * u * (3 - 2 * u)


def hold(t, start, end, fade=0.25):
    return ramp(t, start, fade) * (1 - ramp(t, end - fade, fade))


def settle(t, start, freq=2.8, decay=4.8):
    u = t - start
    return math.exp(-decay * u) * math.sin(2 * math.pi * freq * u) if u >= 0 else 0.0


def kick(t, start, decay=5.5):
    return math.exp(-decay * (t - start)) if t >= start else 0.0


def arm(raised=0.0, forward=0.0, across=0.0, bent=0.0, rolled=0.0):
    return (raised, forward, across, bent, rolled)


def mix(a, b, k):
    return tuple(x + (y - x) * k for x, y in zip(a, b))


REST = (0.0, 0.0, 0.0, 0.0, 0.0)
FACING = 8.0


def seated_base():
    """Plump natural seated pose: chubby feet tilted up in front showing intact brown sole pads."""
    return dict(
        yaw=FACING,
        crouch=16.0,
        bow=-6.0,
        arm_l=arm(raised=-20, forward=26, across=14, bent=18),
        arm_r=arm(raised=-20, forward=26, across=14, bent=18),
        foot_l=(20.0, 26.0, 86.0, 72.0, 14.0),
        foot_r=(20.0, 26.0, 86.0, 72.0, 14.0),
    )


# ---------------------------------------------------------------- All 19 DeskDancer Snorlax clips
def clip_idle(t):
    """9.0s relaxed living idle: calm holds, deep belly breath, gentle belly pat, sleepy yawn, ear twitch."""
    p = dict(yaw=FACING, still=0.6)
    # Slow breathing active during non-still windows, with genuine calm holds so Snorlax rests peacefully
    b1 = bump(t, 0.9, 1.8)
    b2 = bump(t, 3.6, 2.0)
    pat = hold(t, 3.8, 5.4, 0.35)
    taps = max(0.0, math.sin(2 * math.pi * 2.2 * (t - 4.0))) * hold(t, 4.0, 5.2, 0.15)
    yawn = hold(t, 6.4, 8.3, 0.45)
    smack = bump(t, 8.35, 0.25)

    p["breath"] = 1.1 * b1 + 1.3 * b2 + 1.6 * yawn
    p["squash"] = 0.018 * (b1 + b2) - 0.03 * yawn
    p["plump"] = 0.04 * taps
    p["head_nod"] = -2.5 * b1 + 3.0 * pat - 14.0 * yawn + 3.0 * smack
    p["head_tilt"] = 3.5 * pat - 3.0 * yawn
    p["mouth"] = 0.88 * yawn + 0.15 * smack
    p["eye_curve"] = 0.05 + 0.16 * pat - 0.20 * yawn
    p["ears"] = ((4.0 * yawn, 0.0), (-9.0 * bump(t, 2.8, 0.24) + 4.0 * yawn, 0.0))

    al = arm(raised=3.0 * b1 - 10 * pat + 34 * yawn, forward=48 * pat + 12 * yawn, across=36 * pat + 10 * taps, bent=26 * pat + 14 * yawn)
    ar = arm(raised=3.0 * b1 + 38 * yawn, forward=12 * yawn, bent=14 * yawn)
    p["arm_l"], p["arm_r"] = al, ar
    return p


def clip_walk(t):
    """0.88s (22f @ 25fps) heavy right-facing lateral waddle, ground-locked to WalkSpeed=0.55."""
    period, yaw = 0.88, 76.0
    c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
    stride = 0.55 * IDLE_TALL * period / 2
    p = dict(yaw=yaw, head_yaw=-12.0, bow=3.0)
    for key, side, start in (("foot_l", -1, 0.0), ("foot_r", 1, 0.5)):
        mine = stride * eye().flat((0.0, 0.0, FOOT[2] * c - side * FOOT[0] * s))[2] / eye().far
        u = (t / period + start) % 1.0
        if u < 0.5:
            along, up, toes = mine * (0.5 - 2 * u), 0.0, 0.0
        else:
            v = (u - 0.5) / 0.5
            along = mine * (-4 * v ** 3 + 6 * v * v - v - 0.5)
            up = 15.0 * math.sin(math.pi * v) ** 1.15
            toes = 18.0 * math.sin(math.pi * v) * (1 - 1.5 * v)
        p[key] = (side * along * c, up, along * s, toes, -FOOT_OUT)
    ph = 2 * math.pi * t / period
    over = -math.sin(ph + 0.5)
    landed = (2 * t / period) % 1.0
    p.update(
        rock=4.2 * over,
        crouch=4.0 * math.exp(-6 * landed) - 3.5 * abs(math.sin(ph)) ** 1.2,
        plump=0.05 * math.exp(-6 * landed),
        squash=0.03 * math.exp(-6 * landed),
        twist=8.0 * math.cos(ph),
        head_tilt=-2.8 * over,
        head_nod=2.2 * math.cos(2 * ph),
        arm_l=arm(raised=-8 + 5 * max(0, -over), forward=-26 * math.cos(ph), bent=12),
        arm_r=arm(raised=-8 + 5 * max(0, over), forward=26 * math.cos(ph), bent=12),
    )
    return p


def clip_sit(t):
    """8.0s cozy seated loop: calm stillness, happy toe wiggle, slow look-around, contented belly sigh."""
    p = dict(seated_base(), still=0.65)
    wig = hold(t, 1.6, 3.2, 0.25)
    wa = math.sin(2 * math.pi * 1.8 * t) * wig
    wb = math.sin(2 * math.pi * 1.8 * t + 2.1) * wig
    fl, fr = list(p["foot_l"]), list(p["foot_r"])
    fl[3] += 8.0 * wa
    fl[4] += 5.0 * wa
    fr[3] += 8.0 * wb
    fr[4] += 5.0 * wb
    p["foot_l"], p["foot_r"] = tuple(fl), tuple(fr)

    look_h = hold(t, 3.8, 5.6, 0.45)
    sigh = hold(t, 6.1, 7.5, 0.4)
    b = bump(t, 6.1, 1.1)
    p.update(
        head_yaw=22.0 * look_h,
        head_tilt=4.0 * look_h + 4.5 * sigh,
        head_nod=4.0 + 3.0 * wig - 4.0 * b + 3.0 * sigh,
        breath=1.5 * b,
        plump=0.05 * sigh,
        mouth=0.14 * b,
        eye_curve=0.05 + 0.18 * sigh,
    )
    return p


def clip_sleep(t):
    """4.0s peaceful reclined nap with rhythmic belly rise/fall and wobbling sleep bubble."""
    b = 0.5 + 0.5 * math.cos(2 * math.pi * t / 4.0)
    bub_size = 9.0 + 14.0 * (1 - b)
    p = dict(
        seated_base(),
        tip=-18.0,
        pivot=76.0,
        crouch=18.0,
        breath=2.1 * b,
        plump=0.04 * (1 - b),
        head_nod=11.0 - 4.0 * b,
        head_tilt=8.5,
        mouth=0.10 + 0.06 * (1 - b),
        eye_curve=-0.10,
        still=1.0,
        arm_l=arm(raised=-22 + 3 * b, forward=18, across=16, bent=16),
        arm_r=arm(raised=-22 + 3 * b, forward=18, across=16, bent=16),
        ears=((6.0 + 2 * b, 4.0), (7.0 + 2 * b - 9.0 * bump(t, 1.4, 0.25), 4.0)),
    )
    m = Model(p)
    nx, ny, _ = seen(m.head.at((14.0, -3.0, HEAD_FRONT + 4.0)))
    p["fx"] = (("bubble", nx + 0.45 * bub_size, ny + 0.18 * bub_size, dict(size=bub_size, alpha=0.92)),)
    return p


def clip_drag(t):
    """0.80s (16f @ 20fps) dangling heavy plush mate held by the scruff, feet paddling slowly."""
    ph = 2 * math.pi * t / 0.80
    s = math.sin(ph)
    return dict(
        yaw=10.0,
        y=16.0,
        pivot=290.0,
        lean=3.5 * s,
        squash=-0.05,
        mouth=0.22,
        eye_curve=-0.14,
        head_nod=6.0,
        head_tilt=-2.5 * s,
        arm_l=arm(raised=36 + 8 * math.sin(ph + 0.5), forward=8, bent=10),
        arm_r=arm(raised=36 + 8 * math.sin(ph + 2.5), forward=8, bent=10),
        foot_l=(0.0, -10.0 + 5.0 * math.sin(2 * ph), 0.0, -22.0 + 14.0 * math.sin(2 * ph), 4.0),
        foot_r=(0.0, -10.0 - 5.0 * math.sin(2 * ph), 0.0, -22.0 - 14.0 * math.sin(2 * ph), 4.0),
    )


def clip_fall(t):
    """0.48s (12f @ 25fps) airborne drop: arms flung high, ears streaming up, startled mouth."""
    ph = 2 * math.pi * t / 0.48
    s, c = math.sin(ph), math.cos(ph)
    return dict(
        yaw=10.0,
        squash=-0.07,
        plump=-0.03,
        mouth=0.75,
        eye_curve=-0.18,
        head_nod=-8.0,
        still=1.0,
        arm_l=arm(raised=84 + 7 * s, forward=-6 + 4 * c),
        arm_r=arm(raised=84 - 7 * s, forward=-6 - 4 * c),
        foot_l=(3.0, -5.0 + 4.5 * s, 5.0 * c, -22.0, 8.0),
        foot_r=(3.0, -5.0 - 4.5 * s, -5.0 * c, -22.0, 8.0),
        ears=((8.0 + 3.5 * s, 7.0), (8.0 - 3.5 * s, 7.0)),
    )


def clip_dance(t):
    """1.0s (20f @ 20fps) upbeat Tummy Groove used during built-in dance sessions."""
    b = t / 0.5
    hit = math.sin(math.pi * (b % 1.0)) ** 1.6
    side = 1 if int(b) % 2 == 0 else -1
    sw = side * (0.25 + 0.75 * hit)
    return dict(
        yaw=FACING,
        crouch=7.0 * hit,
        squash=0.035 * hit,
        plump=0.04 * hit,
        twist=10.0 * sw,
        rock=3.0 * sw,
        head_yaw=-6.0 * sw,
        head_tilt=5.5 * sw,
        head_nod=4.5 * hit - 1.5,
        eye_curve=0.18 if side > 0 else 0.06,
        mouth=0.24 * hit,
        arm_l=arm(raised=18 + 26 * hit * (side > 0), forward=12, bent=10),
        arm_r=arm(raised=18 + 26 * hit * (side < 0), forward=12, bent=10),
    )


def clip_happy_bounce(t):
    """2.0s (40f @ 20fps) joyful two-hop bounce with belly jiggle and sparkles."""
    b = t / 0.5  # 4 beats
    u = b % 2.0
    air = math.sin(math.pi * (u - 0.35) / 0.85) if 0.35 <= u <= 1.20 else 0.0
    crouch = 11.0 * bump(u, 0.0, 0.42) + 10.0 * bump(u, 1.15, 0.45)
    side = 1 if b < 2.0 else -1
    fx = []
    if 0.45 <= u <= 1.15:
        k = (u - 0.45) / 0.70
        fx.append(("star", side * (115 + 20 * k), 265 + 25 * math.sin(math.pi * k), dict(size=10 * (1 - 0.4 * k), rot=90 * k, alpha=math.sin(math.pi * k))))
    return dict(
        yaw=FACING + 8.0 * side * air,
        y=46.0 * air,
        crouch=crouch,
        squash=0.06 * (crouch / 11.0) - 0.05 * air,
        plump=0.07 * bump(u, 1.18, 0.50),
        rock=4.0 * side * air,
        head_nod=-6.0 * air + 4.0 * (crouch / 11.0),
        eye_curve=0.22,
        mouth=0.45 * air + 0.12,
        arm_l=arm(raised=56 * air + 10, forward=10),
        arm_r=arm(raised=56 * air + 10, forward=10),
        foot_l=(0.0, 6.0 * air, 0.0, -18.0 * air, 4.0 * air),
        foot_r=(0.0, 6.0 * air, 0.0, -18.0 * air, 4.0 * air),
        fx=tuple(fx),
    )


def clip_spin(t):
    """2.0s (40f @ 20fps) full 360-degree 3D pirouette hop with star trail!"""
    u = t / 2.0
    wind = bump(t, 0.0, 0.36)
    spin_u = glide((t - 0.26) / 1.32) if t >= 0.26 else 0.0
    air = math.sin(math.pi * (t - 0.30) / 1.24) if 0.30 <= t <= 1.54 else 0.0
    land = kick(t, 1.54, 6.0) if t >= 1.54 else 0.0
    fx = []
    if 0.32 <= t <= 1.52:
        k = (t - 0.32) / 1.20
        ang = 2 * math.pi * k
        fx.append(("star", 130 * math.cos(ang), 165 + 45 * math.sin(2 * ang), dict(size=11.0, rot=240 * k, alpha=math.sin(math.pi * k))))
    return dict(
        yaw=FACING + 360.0 * spin_u,
        y=38.0 * air,
        crouch=10.0 * wind + 11.0 * land * math.cos(2 * math.pi * 2.0 * max(0.0, t - 1.54)),
        squash=0.05 * wind - 0.04 * air + 0.08 * land,
        plump=0.07 * land,
        eye_curve=0.20,
        mouth=0.35 * air + 0.15 * land,
        arm_l=arm(raised=42 * air + 14 * (1 - wind), forward=12 * wind),
        arm_r=arm(raised=42 * air + 14 * (1 - wind), forward=12 * wind),
        foot_l=(0.0, 5.0 * air, 0.0, -16.0 * air, 0.0),
        foot_r=(0.0, 5.0 * air, 0.0, -16.0 * air, 0.0),
        fx=tuple(fx),
    )


def clip_star_jump(t):
    """2.0s (40f @ 20fps) big star-burst leap with splayed limbs and star ring."""
    wind = bump(t, 0.08, 0.42)
    air = math.sin(math.pi * (t - 0.46) / 0.92) if 0.46 <= t <= 1.38 else 0.0
    land = kick(t, 1.38, 5.5) if t >= 1.38 else 0.0
    fx = []
    if 0.65 <= t <= 1.35:
        u = (t - 0.65) / 0.70
        for k in range(6):
            a = 2 * math.pi * k / 6 + 0.3
            r = 95 + 75 * u ** 0.65
            fx.append(("star", r * math.cos(a), 200 + 0.8 * r * math.sin(a) - 25 * u * u,
                       dict(size=12 * (1 - 0.45 * u), rot=140 * u + 30 * k, alpha=1 - u * u, back=k % 2 == 0)))
    if 1.38 <= t <= 1.82:
        u = (t - 1.38) / 0.44
        for side in (-1, 1):
            fx.append(("dust", side * (105 + 42 * u), 14 + 14 * u, dict(size=20 * (1 - 0.3 * u), alpha=0.85 * (1 - u))))
    return dict(
        yaw=FACING,
        y=72.0 * air,
        crouch=13.0 * wind + 12.0 * land * math.cos(2 * math.pi * 2.0 * max(0.0, t - 1.38)),
        squash=0.08 * wind - 0.06 * air + 0.10 * land,
        plump=0.09 * land,
        head_nod=6.0 * wind - 10.0 * air + 7.0 * land,
        eye_curve=0.24 if air > 0.2 else 0.06,
        mouth=0.65 * air + 0.18 * land,
        arm_l=arm(raised=78 * air - 10 * wind, forward=16 * wind),
        arm_r=arm(raised=78 * air - 10 * wind, forward=16 * wind),
        foot_l=(18.0 * air, 10.0 * air, 0.0, -24.0 * air, 14.0 * air),
        foot_r=(18.0 * air, 10.0 * air, 0.0, -24.0 * air, 14.0 * air),
        fx=tuple(fx),
    )


def clip_belly_drum(t):
    """4.0s (80f @ 20fps) Munchlax-tier Belly Drum: alternating slaps -> rapid drumroll -> joy leap & burst!"""
    b = t / 0.5  # 8 beats
    hits = [(0.5 * k, "lr"[k % 2]) for k in range(1, 8)] + [(4.0 + 0.5 * k, "l") for k in range(4)] + [(4.22 + 0.5 * k, "r") for k in range(4)]
    hits += [(6.0, "l"), (6.0, "r")]
    front = ramp(b, 0.0, 0.45) * (1 - ramp(b, 6.08, 0.25))
    roll = hold(b, 4.0, 6.0, 0.3)
    pulse = math.sin(math.pi * (b % 1.0)) ** 1.5 if b < 6.0 else 0.0
    side = 1 if int(b) % 2 == 0 else -1
    on = ramp(b, 0.0, 0.5) * (1 - ramp(b, 7.5, 0.5))

    p = dict(
        yaw=FACING,
        eye_curve=0.22 if b > 0.25 else 0.05,
        crouch=4.5 * pulse + 3.5 * roll,
        twist=4.5 * side * (0.3 + 0.7 * pulse) * (1 - roll) * on,
        head_nod=4.5 * pulse + 3.0 * roll,
        head_tilt=4.0 * side * (0.3 + 0.7 * pulse) * (1 - roll) * on,
        mouth=(0.24 + 0.20 * pulse + 0.22 * roll) * ramp(b, 0.0, 0.4),
        x=1.6 * roll * math.sin(2 * math.pi * 8 * t),
    )
    wobble, fx = 0.0, []
    # Keep paw slap outside the plump belly surface (forward=68, across=34) so arm never sinks inside torso!
    slap_in = arm(raised=-18, forward=68, across=34, bent=26)
    slap_out = arm(raised=2, forward=52, across=16, bent=18)
    for key, way in (("l", -1), ("r", 1)):
        mine = [h for h, s in hits if s == key]
        before = max([h for h in mine if h <= b], default=None)
        after = min([h for h in mine if h > b], default=None)
        up = 0.0
        if after is not None:
            start = before if before is not None else after - 1.0
            u = (b - start) / max(1e-4, after - start)
            up = math.sin(math.pi * min(1.0, u)) ** 0.7
        elif before is not None:
            up = min(1.0, (b - before) * 3)
        p["arm_" + key] = mix(REST, mix(slap_in, slap_out, up), front)
        for h in mine:
            age = (b - h) * 0.5
            if age >= 0:
                strong = 0.65 if h == 6.0 else (0.55 if h < 4 else 0.42)
                wobble += strong * math.exp(-5.0 * age) * math.cos(2 * math.pi * 3.2 * age)
                if age < 0.14:
                    k = age / 0.14
                    fx.append(("pom", way * 52.0, 132.0, dict(size=(13 + 14 * k) * (1.35 if h == 6.0 else 1.0), alpha=1 - k * k, rot=28.0 * (key == "l") + 24.0 * h)))
    p["plump"] = 0.11 * wobble

    if b >= 6.0:
        leap0, land = 6.28, 7.22
        u = (b - leap0) / (land - leap0)
        air = math.sin(math.pi * u) if 0 <= u <= 1 else 0.0
        thud = kick(b, land, 5.0) if b >= land else 0.0
        up_leap = ramp(b, leap0 - 0.1, 0.3) * (1 - ramp(b, land, 0.55))
        p.update(
            crouch=14.0 * bump(b, 5.95, 0.5) + 14.0 * thud * math.cos(2 * math.pi * 1.5 * max(0.0, b - land)),
            squash=0.08 * bump(b, 5.95, 0.5) - 0.06 * air + 0.11 * thud,
            y=68.0 * air,
            twist=0.0,
            head_tilt=0.0,
            x=0.0,
            head_nod=-9.0 * up_leap + 8.0 * thud,
            mouth=0.24 * (1 - ramp(b, 7.5, 0.4)) + 0.62 * up_leap,
            plump=p["plump"] + (0.10 * math.exp(-9 * (b - land)) * math.cos(2 * math.pi * 1.6 * (b - land)) if b >= land else 0.0),
            arm_l=mix(p["arm_l"], arm(raised=82, forward=-4), up_leap),
            arm_r=mix(p["arm_r"], arm(raised=82, forward=-4), up_leap),
            foot_l=(4 * air, 6 * air, 0, -20 * air, 8 * air),
            foot_r=(4 * air, 6 * air, 0, -20 * air, 8 * air),
        )
        if 0 <= u < 1.25:
            for k in range(8):
                a = 2 * math.pi * k / 8 + 0.25
                far = 95 + 80 * min(1.0, u * 1.1) ** 0.6
                fx.append(("star", far * math.cos(a), 235 + 0.78 * far * math.sin(a) - 28 * u * u,
                           dict(size=12 * (1 - 0.45 * u), alpha=min(1.0, 2.5 * (1.25 - u)), rot=45 * u + 22 * k, back=k % 3 == 0)))
        if 0 <= b - land < 0.55:
            k = (b - land) / 0.55
            for way in (-1, 1):
                fx.append(("dust", way * (105 + 44 * k), 14 + 12 * k, dict(size=20 + 14 * k, alpha=0.88 * (1 - k))))
    p["fx"] = tuple(fx)
    return p


def clip_rollout(t):
    """2.4s (48f @ 20fps) Heavy Rollout: tucks into a chubby ball, spins forward 360 deg with dust & lands heavy!"""
    tuck = hold(t, 0.12, 1.88, 0.28)
    roll_u = glide((t - 0.34) / 1.32) if t >= 0.34 else 0.0
    air = math.sin(math.pi * (t - 0.36) / 1.28) if 0.36 <= t <= 1.64 else 0.0
    land = kick(t, 1.66, 5.5) if t >= 1.66 else 0.0
    fx = []
    if 0.36 <= t <= 1.64:
        k = (t - 0.36) / 1.28
        fx.append(("dust", -85 + 30 * math.sin(6 * k), 18 + 10 * abs(math.sin(8 * k)), dict(size=18.0, alpha=0.75 * math.sin(math.pi * k))))
    if 1.66 <= t <= 2.16:
        k = (t - 1.66) / 0.50
        for side in (-1, 1):
            fx.append(("dust", side * (105 + 45 * k), 14 + 14 * k, dict(size=22 * (1 - 0.25 * k), alpha=0.9 * (1 - k))))
    return dict(
        yaw=FACING + 58.0 * tuck,
        tip=360.0 * roll_u,
        pivot=125.0,
        y=34.0 * air,
        crouch=18.0 * tuck + 12.0 * land,
        squash=0.12 * tuck + 0.10 * land,
        plump=0.12 * tuck + 0.09 * land,
        head_nod=26.0 * tuck + 6.0 * land,
        eye_curve=0.18 if t > 1.7 else -0.10 * tuck,
        arm_l=arm(raised=-22 * tuck, forward=58 * tuck, across=46 * tuck, bent=36 * tuck),
        arm_r=arm(raised=-22 * tuck, forward=58 * tuck, across=46 * tuck, bent=36 * tuck),
        foot_l=(10 * tuck, 28 * tuck, 44 * tuck, 45 * tuck, 0.0),
        foot_r=(10 * tuck, 28 * tuck, 44 * tuck, 45 * tuck, 0.0),
        fx=tuple(fx),
    )


def clip_yawn_pop(t):
    """3.2s (64f @ 20fps) Yawn Bubble Pop: big sleepy yawn -> huge bubble inflates -> POP! startled hop & grin."""
    yawn = hold(t, 0.10, 1.15, 0.30)
    grow = ramp(t, 0.95, 1.15) * (1.0 if t < 2.15 else 0.0)
    pop_u = (t - 2.15) / 0.28
    hop = math.sin(math.pi * (t - 2.18) / 0.38) if 2.18 <= t <= 2.56 else 0.0
    grin = hold(t, 2.50, 3.10, 0.22)

    p = dict(
        yaw=FACING,
        y=34.0 * hop,
        crouch=6.0 * bump(t, 2.54, 0.34),
        squash=-0.04 * yawn - 0.05 * hop + 0.08 * bump(t, 2.54, 0.32),
        plump=0.06 * bump(t, 2.54, 0.36),
        breath=1.5 * yawn + 0.8 * grow,
        head_nod=-14.0 * yawn + 8.0 * grow - 6.0 * hop + 3.0 * grin,
        head_tilt=6.0 * grow + 4.0 * grin,
        mouth=0.90 * yawn + 0.12 * grow + 0.42 * hop + 0.18 * grin,
        eye_curve=-0.16 * yawn - 0.10 * grow + 0.24 * grin,
        arm_l=arm(raised=38 * yawn + 48 * hop, forward=12 * yawn, bent=16 * yawn),
        arm_r=arm(raised=42 * yawn + 48 * hop, forward=12 * yawn, bent=16 * yawn),
    )
    m = Model(p)
    nx, ny, _ = seen(m.head.at((14.0, -3.0, HEAD_FRONT + 5.0)))
    fx = []
    if 0.95 <= t < 2.15:
        sz = 8.0 + 22.0 * grow * (1 + 0.05 * math.sin(2 * math.pi * 4 * t))
        fx.append(("bubble", nx + 0.5 * sz, ny + 0.2 * sz, dict(size=sz, alpha=0.94)))
    elif 0.0 <= pop_u <= 1.0:
        fx.append(("pop", nx + 15.0, ny + 6.0, dict(size=30.0, open_=pop_u, alpha=1.0 - pop_u * pop_u)))
    p["fx"] = tuple(fx)
    return p


def clip_rest_groove(t):
    """3.2s (64f @ 20fps) Rest Recovery Groove: dreamy swaying snooze dance with warm healing sparkles."""
    w = 2 * math.pi * t / 1.6
    s = math.sin(w)
    b = 0.5 + 0.5 * math.cos(w)
    fx = []
    for k in range(4):
        age = (t / 1.6 + 0.25 * k) % 1.0
        ang = 2 * math.pi * (k / 4.0 + 0.35 * age)
        rx_ = 115.0 * math.cos(ang)
        ry_ = 95.0 + 185.0 * age
        fx.append(("star", rx_, ry_, dict(size=9.5 * math.sin(math.pi * age), rot=160 * age + 40 * k, alpha=0.9 * math.sin(math.pi * age))))
    fx.append(("glow", 0.0, 175.0, dict(size=125.0 + 18.0 * b, alpha=0.18 + 0.10 * b, back=True)))
    return dict(
        yaw=FACING + 6.0 * s,
        rock=5.5 * s,
        sway=4.0 * s,
        crouch=6.0 * (1 - b),
        breath=1.6 * b,
        plump=0.05 * (1 - b),
        head_tilt=7.5 * s,
        head_nod=6.0 - 4.0 * b,
        eye_curve=0.18,
        mouth=0.14 * b,
        arm_l=arm(raised=18 + 12 * b, forward=18, across=12, bent=16),
        arm_r=arm(raised=18 + 12 * b, forward=18, across=12, bent=16),
        fx=tuple(fx),
    )


def clip_giga_stomp(t):
    """2.4s (48f @ 20fps) Giga Impact Stomp: alternating heavy sumo stomps with ground shockwaves!"""
    # Left stomp at t=0.55, Right stomp at t=1.65
    l_lift = bump(t, 0.10, 0.46)
    l_hit = kick(t, 0.54, 6.0) if 0.54 <= t < 1.25 else 0.0
    r_lift = bump(t, 1.20, 0.46)
    r_hit = kick(t, 1.64, 6.0) if t >= 1.64 else 0.0

    fx = []
    for hit_t, side in ((0.54, -1), (1.64, 1)):
        if hit_t <= t <= hit_t + 0.48:
            u = (t - hit_t) / 0.48
            fx.append(("dust", side * (85 + 52 * u), 12 + 14 * u, dict(size=24 * (1 - 0.25 * u), alpha=0.9 * (1 - u))))
            fx.append(("pom", side * 82, 16, dict(size=18 + 18 * u, rot=25 * side, alpha=(1 - u) ** 1.6)))
    return dict(
        yaw=FACING,
        rock=-7.5 * l_lift + 4.5 * l_hit + 7.5 * r_lift - 4.5 * r_hit,
        crouch=11.0 * (l_hit + r_hit),
        squash=0.09 * (l_hit + r_hit) - 0.03 * (l_lift + r_lift),
        plump=0.10 * (l_hit + r_hit),
        bow=6.0 * (l_hit + r_hit),
        head_nod=7.0 * (l_hit + r_hit) - 4.0 * (l_lift + r_lift),
        eye_curve=-0.16 if (l_hit + r_hit) > 0.25 else 0.08,
        mouth=0.38 * (l_hit + r_hit) + 0.15 * (l_lift + r_lift),
        arm_l=arm(raised=46 * l_lift + 16 * l_hit, forward=14 * l_hit, bent=14),
        arm_r=arm(raised=46 * r_lift + 16 * r_hit, forward=14 * r_hit, bent=14),
        foot_l=(8 * l_lift, 38 * l_lift, 14 * l_lift, -18 * l_lift, 8 * l_lift),
        foot_r=(8 * r_lift, 38 * r_lift, 14 * r_lift, -18 * r_lift, 8 * r_lift),
        fx=tuple(fx),
    )


def clip_look_around(t):
    """3.6s (72f @ 20fps) curious slow look-left, look-right with shading paw & happy nod."""
    left_h = hold(t, 0.35, 1.55, 0.35)
    right_h = hold(t, 1.75, 2.95, 0.35)
    nod = bump(t, 3.00, 0.45)
    return dict(
        yaw=FACING - 12.0 * left_h + 14.0 * right_h,
        twist=-10.0 * left_h + 10.0 * right_h,
        sway=-3.0 * left_h + 3.0 * right_h,
        head_yaw=-26.0 * left_h + 26.0 * right_h,
        head_tilt=-4.0 * left_h + 4.0 * right_h,
        head_nod=-3.0 * (left_h + right_h) + 7.0 * nod,
        eye_curve=0.05 + 0.18 * nod,
        mouth=0.18 * nod,
        arm_l=arm(raised=52 * left_h, forward=28 * left_h, across=24 * left_h, bent=28 * left_h),
        arm_r=arm(raised=52 * right_h, forward=28 * right_h, across=24 * right_h, bent=28 * right_h),
    )


def clip_yawn(t):
    """3.2s (64f @ 20fps) big sleepy stretch, wide 3D carved yawn, lip smacks & settle."""
    wide = hold(t, 0.30, 2.15, 0.55)
    stretch = hold(t, 0.35, 2.10, 0.55)
    smack = bump(t, 2.30, 0.24) + bump(t, 2.62, 0.24)
    return dict(
        yaw=FACING,
        breath=1.8 * wide,
        bow=-9.0 * stretch,
        squash=-0.04 * stretch + 0.03 * bump(t, 2.25, 0.4),
        head_nod=-22.0 * wide + 4.0 * smack,
        head_tilt=4.5 * wide,
        mouth=0.96 * wide + 0.18 * smack,
        eye_curve=0.05 - 0.22 * wide + 0.12 * smack,
        arm_l=arm(raised=48 * stretch, forward=-10 * stretch, bent=16 * stretch),
        arm_r=arm(raised=52 * stretch, forward=-10 * stretch, bent=16 * stretch),
        ears=((6.0 * wide, 2.0 * wide), (6.0 * wide, 2.0 * wide)),
    )


def clip_body_slam(t):
    """2.2s (44f @ 20fps) Body Slam: deep wind-up -> high belly-flop hangtime -> ground-shaking impact at F23!"""
    # Impact at t = 1.15s -> frame index 23 at 20 fps (triggerFrame = 23)
    wind = bump(t, 0.05, 0.48)
    air = math.sin(math.pi * (t - 0.46) / 0.69) if 0.46 <= t <= 1.15 else 0.0
    thud = kick(t, 1.15, 5.2) if t >= 1.15 else 0.0
    wob = settle(t, 1.15, 3.2, 4.5)
    fx = []
    if 1.15 <= t <= 1.75:
        u = (t - 1.15) / 0.60
        for side in (-1, 1):
            fx.append(("dust", side * (105.0 + 62.0 * u), 14.0 + 18.0 * u, dict(size=28.0 * (1 - 0.3 * u), alpha=0.92 * (1 - u))))
            fx.append(("dust", side * (70.0 + 40.0 * u), 10.0 + 10.0 * u, dict(size=18.0 * (1 - 0.3 * u), alpha=0.75 * (1 - u))))
    return dict(
        yaw=FACING,
        y=92.0 * air,
        crouch=16.0 * wind + 18.0 * thud,
        squash=0.14 * wind - 0.09 * air + 0.22 * thud + 0.06 * wob,
        plump=0.20 * thud + 0.08 * wob,
        bow=12.0 * wind - 14.0 * air + 14.0 * thud,
        head_nod=8.0 * wind - 14.0 * air + 12.0 * thud,
        eye_curve=-0.20 if (air > 0.2 or thud > 0.25) else 0.14 * ramp(t, 1.6, 0.3),
        mouth=0.55 * air + 0.35 * thud,
        arm_l=arm(raised=68 * air + 18 * thud - 12 * wind, forward=24 * wind),
        arm_r=arm(raised=68 * air + 18 * thud - 12 * wind, forward=24 * wind),
        foot_l=(10 * air, 14.0 * air, 0.0, -26.0 * air, 10 * air),
        foot_r=(10 * air, 14.0 * air, 0.0, -26.0 * air, 10 * air),
        fx=tuple(fx),
    )


def clip_snack_feast(t):
    """8.0s (160f @ 20fps) Munchlax-style 3D Snack Feast Nap: berry bowl pops in, Snorlax eats an apple & berries with crumbs, pats belly, dozes with bubble & wakes!"""
    p = dict(yaw=FACING)
    fx, things = [], []

    # Bowl pops in at t=0.45, held until t=5.0, pops away at t=5.15; cozy satisfied belly-pat & mini-doze 5.3..7.4
    bowl_on = hold(t, 0.45, 5.15, 0.20)
    hold_arms = hold(t, 0.55, 5.05, 0.30)

    arm_l = mix(REST, arm(raised=-6, forward=54, across=32, bent=26), hold_arms)
    arm_r = mix(REST, arm(raised=-6, forward=54, across=32, bent=26), hold_arms)

    nod = 6.0 * hold_arms
    mouth = 0.0
    eye_c = 0.05
    plump = 0.0
    breath = 0.0
    head_sq = 0.0
    tilt = 0.0

    # Pop-in VFX
    if 0.35 <= t < 0.85:
        u = (t - 0.35) / 0.50
        for k in range(5):
            a = 2 * math.pi * k / 5 + 0.2
            r = 16 + 48 * u
            fx.append(("star", r * math.cos(a), 118 + r * math.sin(a), dict(size=8 * (1 - 0.5 * u), rot=180 * u + 30 * k, alpha=1 - u * u)))

    # Three big bites: Apple (t=1.0..2.1), Oran Berry (t=2.2..3.3), Sitrus Berry toss & catch (t=3.4..4.7)
    snacks = [
        ("apple", 1.0, 1.65, False, "apple"),
        ("oran", 2.15, 2.80, False, "oran"),
        ("sitrus", 3.30, 4.15, True, "sitrus"),
    ]

    m_base = Model(dict(yaw=FACING))
    bowl_pos = np.array(m_base.upper.at((0.0, 106.0, 134.0)))
    mouth_pos = np.array(m_base.head.at((0.0, MOUTH_Y + 2.0, HEAD_FRONT + 8.0)))

    if bowl_on > 0.02:
        b_scale = BOWL_R * min(1.0, (t - 0.40) / 0.16) * (1.0 - ramp(t, 5.05, 0.16))
        if b_scale > 1.5:
            things.append(("bowl", tuple(bowl_pos), b_scale, FACING, 0.0))
            sunk = ramp(t, 1.2, 3.4)
            if sunk < 0.96:
                things.append(("heap", tuple(bowl_pos + np.array([0.0, 16.0 - 8.0 * sunk, 0.0])), b_scale * (1.0 - 0.22 * sunk), FACING, 0.0))

    for idx, (kind_name, t0, t_eat, tossed, crumb_tint) in enumerate(snacks):
        offset = np.array([(-14.0, 24.0, 4.0), (14.0, 23.0, 5.0), (0.0, 26.0, -2.0)][idx])
        item_sz = APPLE_R * (0.90 if kind_name == "apple" else 0.78)
        if t < t0 and bowl_on > 0.5:
            things.append((kind_name, tuple(bowl_pos + offset), item_sz, 20.0 * idx, 0.0))
        elif t0 <= t < t_eat:
            u = (t - t0) / (t_eat - t0)
            start_pt = bowl_pos + offset
            pos = start_pt + (mouth_pos - start_pt) * glide(u)
            if tossed:
                pos[1] += 135.0 * 4 * u * (1 - u)
                nod -= 18.0 * math.sin(math.pi * u)
            else:
                pos[1] += 26.0 * math.sin(math.pi * u)
                arm_r = mix(arm_r, arm(raised=24, forward=62, across=38, bent=34), math.sin(math.pi * u))
            things.append((kind_name, tuple(pos), item_sz, 180.0 * u, 90.0 * u if tossed else 12.0))
            mouth = max(mouth, 0.88 * bump(u, 0.28, 0.72))
            eye_c = 0.20
        # Chewing & crumbs right after bite
        chew_u = t - t_eat
        if 0.0 <= chew_u < 0.75:
            ch = max(0.0, math.sin(2 * math.pi * 3.0 * chew_u))
            mouth = max(mouth, 0.22 * ch)
            head_sq += 0.06 * kick(chew_u, 0.0, 8.0) + 0.03 * ch
            nod += 5.0 * ch
            tilt += 3.0 * math.sin(2 * math.pi * 3.0 * chew_u)
            plump += 0.05 * bump(chew_u, 0.35, 0.40)
            eye_c = 0.24
            mx, my, _ = seen(mouth_pos)
            for k in range(4):
                rnd = random.Random(200 + idx * 17 + k)
                age = chew_u / 0.65
                if 0.04 < age < 1.0:
                    fx.append(("crumb", mx + rnd.uniform(-55, 55) * age ** 0.7, my + rnd.uniform(8, 36) * age - 110 * age * age,
                               dict(size=rnd.uniform(3.5, 5.2), rot=rnd.uniform(0, 180) + 260 * age, alpha=1 - age ** 3, tint=crumb_tint)))

    # Bowl pops away at t=5.10 + happy belly pat & brief snooze bubble (5.25..7.55)
    if 5.05 <= t < 5.45:
        u = (t - 5.05) / 0.40
        bx, by, _ = seen(bowl_pos + np.array([0.0, 14.0, 0.0]))
        for k in range(4):
            a = 2 * math.pi * k / 4 + 0.4
            fx.append(("dust", bx + (14 + 34 * u) * math.cos(a), by + (10 + 24 * u) * math.sin(a), dict(size=14 * (1 - 0.5 * u), alpha=(1 - u) ** 1.5)))

    pat = hold(t, 5.25, 7.55, 0.35)
    if pat > 0:
        taps = max(0.0, math.sin(2 * math.pi * 2.0 * (t - 5.4))) * hold(t, 5.35, 6.35, 0.15)
        arm_l = mix(arm_l, arm(raised=-12, forward=50, across=40 + 10 * taps, bent=28), pat)
        arm_r = mix(arm_r, arm(raised=-12, forward=50, across=40 + 10 * taps, bent=28), pat)
        plump += 0.08 * pat + 0.03 * taps
        breath += 1.6 * pat
        nod += 9.0 * hold(t, 6.2, 7.5, 0.3)
        tilt += 6.0 * hold(t, 6.2, 7.5, 0.3)
        eye_c = 0.22 if t < 6.25 else -0.10
        if 6.30 <= t < 7.35:
            bsz = 8.0 + 12.0 * ramp(t, 6.30, 0.85)
            nx, ny, _ = seen(m_base.head.at((14.0, -4.0, HEAD_FRONT + 4.0)))
            fx.append(("bubble", nx + 0.45 * bsz, ny + 0.15 * bsz, dict(size=bsz, alpha=0.90)))
        elif 7.35 <= t < 7.58:
            pu = (t - 7.35) / 0.23
            nx, ny, _ = seen(m_base.head.at((14.0, -4.0, HEAD_FRONT + 4.0)))
            fx.append(("pop", nx + 10.0, ny + 4.0, dict(size=20.0, open_=pu, alpha=1 - pu * pu)))

    p.update(
        head_nod=nod,
        head_tilt=tilt,
        head_squash=head_sq,
        mouth=min(1.0, mouth),
        eye_curve=eye_c,
        plump=plump,
        breath=breath,
        arm_l=arm_l,
        arm_r=arm_r,
        things=tuple(things),
        fx=tuple(fx),
    )
    return p


CLIPS = {
    # key: (file, menu name or None, fn, duration_s, fps, loop, stands_on_floor)
    "idle": ("idle.webp", None, clip_idle, 9.0, 14, True, True),
    "walk": ("walk.webp", None, clip_walk, 0.88, 25, True, True),
    "sit": ("sit.webp", None, clip_sit, 8.0, 12, True, True),
    "sleep": ("sleep.webp", None, clip_sleep, 4.0, 12, True, True),
    "drag": ("drag.webp", None, clip_drag, 0.80, 20, True, False),
    "fall": ("fall.webp", None, clip_fall, 0.48, 25, True, False),
    "dance": ("dance.webp", "Dance", clip_dance, 1.0, 20, True, True),
    "dance_happy_bounce": ("dance_happy_bounce.webp", "Happy Bounce", clip_happy_bounce, 2.0, 20, True, True),
    "dance_spin": ("dance_spin.webp", "Spin", clip_spin, 2.0, 20, True, True),
    "dance_star_jump": ("dance_star_jump.webp", "Star Jump", clip_star_jump, 2.0, 20, True, True),
    "dance_belly_drum": ("dance_belly_drum.webp", "Belly Drum Beat", clip_belly_drum, 4.0, 20, True, True),
    "dance_rollout": ("dance_rollout.webp", "Heavy Rollout", clip_rollout, 2.4, 20, True, True),
    "dance_yawn_pop": ("dance_yawn_pop.webp", "Yawn Bubble Pop", clip_yawn_pop, 3.2, 20, True, True),
    "dance_rest_groove": ("dance_rest_groove.webp", "Rest Recovery Groove", clip_rest_groove, 3.2, 20, True, True),
    "dance_giga_stomp": ("dance_giga_stomp.webp", "Giga Impact Stomp", clip_giga_stomp, 2.4, 20, True, True),
    "action_look_around": ("action_look_around.webp", "Look Around", clip_look_around, 3.6, 20, False, True),
    "action_yawn": ("action_yawn.webp", "Yawn", clip_yawn, 3.2, 20, False, True),
    "action_body_slam": ("action_body_slam.webp", "Body Slam", clip_body_slam, 2.2, 20, False, True),
    "action_snack_feast": ("action_snack_feast.webp", "Snack Feast Nap", clip_snack_feast, 8.0, 20, False, True),
}

HEIGHT = 150
QUALITY = 94
ANCHOR = ((0 - X0) * OUT, (Y1 - 0) * OUT)


def _draw_worker(args):
    pose, ss = args
    return to_image(render(dict(pose), ss=ss))


def draw(pose, ss=None):
    return to_image(render(dict(pose), ss=ss))


_POOL = None


def _get_pool(workers):
    global _POOL
    if _POOL is None:
        _POOL = multiprocessing.Pool(processes=workers)
    return _POOL


def draw_all(poses, ss=None):
    """Render frames across all CPU cores using a persistent worker pool."""
    shapes()
    ss_val = ss or SS
    if len(poses) <= 2 or os.environ.get("SNORLAX_NO_POOL") == "1":
        return [draw(p, ss=ss_val) for p in poses]
    workers = max(1, (os.cpu_count() or 4) - 1)
    pool = _get_pool(workers)
    return pool.map(_draw_worker, [(p, ss_val) for p in poses], chunksize=max(1, len(poses) // (workers * 2)))


def frames_of(key):
    _, _, clip, seconds, fps, loop, stands = CLIPS[key]
    count = max(1, int(round(seconds * fps)))
    poses = springs([clip(i / fps) for i in range(count)], fps, loop)
    if not loop:
        poses[-1] = springs([clip_idle(0.0)] * 3, fps, False)[0]
    if stands:
        poses = [stand(p) for p in poses]
    frames = []
    for pose in poses:
        key_p = neat(pose)
        if frames and frames[-1][2] == key_p:
            frames[-1][1] += 1000.0 / fps
        else:
            frames.append([pose, 1000.0 / fps, key_p])
    return [[p, ms] for p, ms, _ in frames]


def drawn(images):
    used = np.max([np.asarray(im)[..., 3] for im in images], axis=0) > 12
    cols, rows = np.nonzero(used.any(axis=0))[0], np.nonzero(used.any(axis=1))[0]
    return int(cols[0]), int(rows[0]), int(cols[-1]) + 1, int(rows[-1]) + 1


def turn_sheet(path):
    shots = draw_all([stand(dict(yaw=45.0 * k)) for k in range(8)])
    box = (int(ANCHOR[0] - 200 * OUT), int(ANCHOR[1] - 330 * OUT), int(ANCHOR[0] + 200 * OUT), int(ANCHOR[1] + 40 * OUT))
    cw, ch = box[2] - box[0], box[3] - box[1]
    page = Image.new("RGBA", (4 * cw, 2 * ch), (246, 248, 252, 255))
    draw_ctx = ImageDraw.Draw(page)
    for k, im in enumerate(shots):
        ox, oy = (k % 4) * cw, (k // 4) * ch
        page.alpha_composite(im.crop(box), (ox, oy))
        draw_ctx.text((ox + 12, oy + 10), f"{k * 45} deg", fill=(70, 82, 98, 255))
    page.convert("RGB").save(path)
    print(f"Saved turnaround: {path} ({page.width}x{page.height})")


def showcase(path):
    picks = [
        ("Idle (3/4)", stand(clip_idle(0.0))),
        ("Walk", stand(clip_walk(0.22))),
        ("Sit (Foot Pads)", stand(clip_sit(0.5))),
        ("Sleep", stand(clip_sleep(2.0))),
        ("Yawn", stand(clip_yawn(1.2))),
        ("Belly Drum", stand(clip_belly_drum(1.25))),
        ("Body Slam", stand(clip_body_slam(1.18))),
        ("Snack Feast", stand(clip_snack_feast(1.32))),
    ]
    shots = draw_all([p for _, p in picks])
    idle_box = shots[0].getbbox()
    scale = 235.0 / (idle_box[3] - idle_box[1])
    cw, ch = 290, 320
    floor_y = ch - 44
    page = Image.new("RGBA", (len(picks) * cw, ch), (28, 32, 54, 255))
    draw_ctx = ImageDraw.Draw(page)
    for i, ((label, _), im) in enumerate(zip(picks, shots)):
        resized = im.resize((round(im.width * scale), round(im.height * scale)), Image.Resampling.LANCZOS)
        ax, ay = ANCHOR[0] * scale, ANCHOR[1] * scale
        ox = int(round(i * cw + cw * 0.5 - ax))
        oy = int(round(floor_y - ay))
        page.alpha_composite(resized, (ox, oy))
        draw_ctx.text((i * cw + 14, ch - 28), label, fill=(240, 244, 252, 255))
    page.convert("RGB").save(path)
    print(f"Saved showcase: {path} ({page.width}x{page.height})")


def check(built):
    if not built or not ("idle" in built or (PACK / CLIPS["idle"][0]).exists()):
        return
    if "idle" in built:
        left, top, right, bottom = built["idle"][0]
    else:
        im = Image.open(PACK / CLIPS["idle"][0])
        frames = []
        for i in range(getattr(im, "n_frames", 1)):
            im.seek(i)
            frames.append(im.convert("RGBA"))
        left, top, right, bottom = drawn(frames)
    tall = bottom - top
    aspect = min(2.5, max(0.3, (right - left) / tall))
    for key, ((left, top, right, bottom), (ax, ay)) in built.items():
        resting = key in ("idle", "walk", "sit", "sleep")
        most = (max(0.5 * aspect, 0.2 + 0.2 * aspect) + 0.16, 1.22, 0.10) if resting else (max(0.85, (aspect + 1) / 2), 1.81, 0.14)
        reach = (max(ax - left, right - ax) / tall, (ay - top) / tall, (bottom - ay) / tall)
        if any(r > m for r, m in zip(reach, most)):
            print(
                f"  WARN {key}: reaches ({reach[0]:.2f}x, {reach[1]:.2f}up, {reach[2]:.2f}dn) vs window limit "
                f"({most[0]:.2f}, {most[1]:.2f}, {most[2]:.2f})"
            )


def main():
    args = sys.argv[1:]
    PACK.mkdir(parents=True, exist_ok=True)
    if "--turn" in args:
        return turn_sheet(HERE / "turn.png")
    if "--showcase" in args:
        return showcase(HERE / "showcase.png")

    only = [a for a in args if not a.startswith("--")]
    for name in only:
        if name not in CLIPS:
            sys.exit(f"Unknown clip '{name}'. Available: {', '.join(CLIPS)}")

    old = json.loads((PACK / "character.json").read_text(encoding="utf-8")) if (PACK / "character.json").exists() else {}
    manifest = {"name": "Snorlax", "height": old.get("height", HEIGHT), "facing": "right", "removeBackground": False, "clips": {}}
    sheet_rows, built = [], {}

    for key, (file, name, _, _, fps, loop, _) in CLIPS.items():
        if only and key not in only:
            if key in old.get("clips", {}):
                manifest["clips"][key] = old["clips"][key]
            continue

        frames = frames_of(key)
        images = draw_all([p for p, _ in frames])
        boxes = [im.getbbox() for im in images]
        x0 = max(0, min(b[0] for b in boxes if b) - 2)
        y0 = max(0, min(b[1] for b in boxes if b) - 2)
        x1 = min(images[0].width, max(b[2] for b in boxes if b) + 2)
        y1 = min(images[0].height, max(b[3] for b in boxes if b) + 2)
        images = [im.crop((x0, y0, x1, y1)) for im in images]

        ends = np.round(np.cumsum([ms for _, ms in frames]) / 10) * 10
        durations = [int(max(20, d)) for d in np.diff(np.concatenate([[0], ends]))]

        out_path = PACK / file
        images[0].save(
            out_path,
            save_all=True,
            append_images=images[1:],
            duration=durations,
            loop=0 if loop else 1,
            lossless=False,
            quality=QUALITY,
            alpha_quality=100,
            method=4,
            minimize_size=False,
        )

        anchor = [round(ANCHOR[0] - x0, 1), round(ANCHOR[1] - y0, 1)]
        built[key] = (drawn(images), anchor)
        if key == "idle":
            high = built[key][0][3] - built[key][0][1]
            box0 = drawn([draw(stand(clip_idle(0.0)))])
            manifest["height"] = int(round(HEIGHT * high / max(1, box0[3] - box0[1])))

        entry = {"file": file, "anchor": anchor, "loop": loop}
        if name:
            entry["name"] = name
        if key == "action_body_slam":
            # Compute exact deduplicated frame index corresponding to t = 1.15s impact!
            cum_s = np.cumsum(durations) / 1000.0
            trig_idx = int(np.searchsorted(cum_s, 1.15))
            trig_idx = max(1, min(len(durations) - 1, trig_idx))
            entry["sound"] = "body_slam.wav"
            entry["interaction"] = {
                "type": "slam_bounce",
                "triggerFrame": trig_idx,
                "target": "all_other_mates_same_monitor",
                "cooldownMs": 8000,
                "interruptStates": ["idle", "walk", "sit", "nap", "dance"],
                "slam": {
                    "impulseY": -420,
                    "impulseX": 140,
                    "distanceFalloff": True,
                    "minFalloff": 0.45,
                    "restitution": 0.25,
                },
                "vfx": {"style": "slam_shockwave", "particleCount": 24, "tintHex": "#D9C3A3"},
            }
        manifest["clips"][key] = entry
        sheet_rows.append((key, images))
        print(
            f"{file:26s}: {len(images):3d} frames ({images[0].width}x{images[0].height}), "
            f"{sum(durations)/1000:.2f}s, {out_path.stat().st_size // 1024} KB",
            flush=True,
        )

    (PACK / "character.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    check(built)

    if "--sheet" in args and sheet_rows:
        cell = 150
        cols = 14
        rows = sum((min(len(im), 42) + cols - 1) // cols for _, im in sheet_rows)
        sheet = Image.new("RGBA", (cols * cell, rows * cell), (36, 40, 58, 255))
        r = 0
        for _, images in sheet_rows:
            pick = images if len(images) <= 42 else [images[int(i * len(images) / 42)] for i in range(42)]
            for i, im in enumerate(pick):
                thumb = im.copy()
                thumb.thumbnail((cell - 8, cell - 8), Image.Resampling.LANCZOS)
                sheet.alpha_composite(thumb, ((i % cols) * cell + (cell - thumb.width) // 2, (r + i // cols) * cell + (cell - thumb.height) // 2))
            r += (len(pick) + cols - 1) // cols
        sheet.save(HERE / "sheet.png")
        print(f"Saved sheet: {HERE / 'sheet.png'}")


if __name__ == "__main__":
    try:
        main()
    finally:
        if _POOL is not None:
            _POOL.close()
            _POOL.join()
