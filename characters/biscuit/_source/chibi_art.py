"""Draws chibi characters, and turns their animations into the animated WebP files and
character.json that DeskDancer reads.

It comes from the author's other app, where the characters are called buddies and several are
drawn with it; here it is used by Biscuit's script (make_frames.py, next to it), together with
puppet_art.py. Biscuit is made from a picture, so of this file it uses the small helpers
(clamp, lerp, ramp, smooth, bump, spline...), the Canvas, for the few things that are drawn
from shapes (a biscuit, hearts, stars, dust), and build_clip, build_pack and showcase. The
rest (eyes, mouths, limbs, hands for characters drawn wholly from shapes) is kept so that
another character can be drawn with it.
It is not part of the app; it needs Python 3, numpy and Pillow:

    pip install numpy pillow

How a picture is made
---------------------
Everything is drawn in "units": x = 0 runs up the middle of the character and y = 0 is the
floor, with y growing downwards as it does on screen. A Canvas turns units into pixels, four
times larger than the picture is saved (SS), and the picture is averaged down at the end,
which is where the smooth edges come from.

Each part of a character (a sleeve, the hat, an eye) is a shape: a list of points, usually
made smooth with spline(). Painting a shape gives a Mask, and the shading of the part is
painted inside that mask, so it can never spill over the edge:

    m = cv.fill(coat_points, COAT, line=COAT_LINE)      # the flat colour and its outline
    cv.shade(m, COAT_SHADE)                             # a hard-edged shadow, away from the light
    cv.rim(m, COAT_LIGHT)                               # a thin band of light on the lit edge
    cv.paint(m & cv.mask(fold_points), COAT_SHADE)      # any shape, cut to the coat

The light comes from the upper right, where the characters look (they face right, so they
are lit from the front). push() and pop() move, turn and squash everything drawn between
them, which is how a head tilts or a whole character leans.

How an animation is made
------------------------
A clip is a function of time that returns a pose (a dict). build_pack() samples every clip,
lets the cloth and the hair follow through on springs (the character's prepare(), using
follow()), draws each frame with the character's own render(pose, density), which returns the
whole scene as an RGBA array, keeps a frame only when it differs from the one before (the one
before is then shown for longer), crops the clip to what it uses, and saves it as an animated
WebP file, with the point between the feet ("anchor") in character.json.

showcase() draws the picture of a character in the README: a few moments side by side.
"""
import json
import math

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

SS = 4                                   # drawn this many times larger than saved


# ---------------------------------------------------------------- numbers
def clamp(v, lo=0.0, hi=1.0):
    return max(lo, min(hi, v))


def lerp(a, b, u):
    return a + (b - a) * u


def ramp(t, a, b):
    """0 before a, 1 after b, a straight line between."""
    return clamp((t - a) / (b - a)) if b > a else float(t >= b)


def smooth(t, a, b):
    """Like ramp, but easing in and out."""
    u = ramp(t, a, b)
    return u * u * (3 - 2 * u)


def bump(t, a, up, hold, down):
    """Rises from a over `up` seconds, holds, and falls again: 0..1..0."""
    return smooth(t, a, a + up) * (1 - smooth(t, a + up + hold, a + up + hold + down))


def rnd(i, k=0):
    """A number from 0 to 1 that is always the same for the same i and k."""
    return (math.sin(i * 127.1 + k * 311.7 + 1.3) * 43758.5453) % 1.0


def wave(t, period, phase=0.0):
    return math.sin(2 * math.pi * (t / period + phase))


def turn(x, y, degrees, about=(0.0, 0.0)):
    """The point (x, y) turned `degrees` clockwise (on screen) about `about`."""
    a = math.radians(degrees)
    c, s = math.cos(a), math.sin(a)
    dx, dy = x - about[0], y - about[1]
    return about[0] + dx * c - dy * s, about[1] + dx * s + dy * c


def mix(c0, c1, u):
    """A colour between two colours (RGB or RGBA)."""
    return tuple(round(a + (b - a) * u) for a, b in zip(c0, c1))


# ---------------------------------------------------------------- shapes
def oval(cx, cy, rx, ry, rot=0.0, n=48):
    """The outline of an ellipse, turned `rot` degrees, as a list of points."""
    c, s = math.cos(math.radians(rot)), math.sin(math.radians(rot))
    pts = []
    for i in range(n):
        a = 2 * math.pi * i / n
        x, y = rx * math.cos(a), ry * math.sin(a)
        pts.append((cx + x * c - y * s, cy + x * s + y * c))
    return pts


def arc(cx, cy, rx, ry, a0, a1, n=24):
    """Points along an ellipse from angle a0 to a1 (degrees, clockwise from the right)."""
    return [(cx + rx * math.cos(math.radians(lerp(a0, a1, i / (n - 1)))),
             cy + ry * math.sin(math.radians(lerp(a0, a1, i / (n - 1))))) for i in range(n)]


def spline(points, closed=True, n=10):
    """A smooth curve through the points (a centripetal Catmull-Rom spline, which never loops
    or overshoots), as a list of points with `n` steps between each pair."""
    pts = [np.array(p, float) for p in points]
    if len(pts) < 3:
        return [tuple(p) for p in pts]
    if closed:
        ctrl = [pts[-1]] + pts + [pts[0], pts[1]]
    else:
        ctrl = [2 * pts[0] - pts[1]] + pts + [2 * pts[-1] - pts[-2]]
    out = []
    for i in range(1, len(ctrl) - 2):
        p0, p1, p2, p3 = ctrl[i - 1], ctrl[i], ctrl[i + 1], ctrl[i + 2]
        t0 = 0.0
        t1 = t0 + max(np.linalg.norm(p1 - p0), 1e-6) ** 0.5
        t2 = t1 + max(np.linalg.norm(p2 - p1), 1e-6) ** 0.5
        t3 = t2 + max(np.linalg.norm(p3 - p2), 1e-6) ** 0.5
        for t in np.linspace(t1, t2, n, endpoint=False):
            a1 = (t1 - t) / (t1 - t0) * p0 + (t - t0) / (t1 - t0) * p1
            a2 = (t2 - t) / (t2 - t1) * p1 + (t - t1) / (t2 - t1) * p2
            a3 = (t3 - t) / (t3 - t2) * p2 + (t - t2) / (t3 - t2) * p3
            b1 = (t2 - t) / (t2 - t0) * a1 + (t - t0) / (t2 - t0) * a2
            b2 = (t3 - t) / (t3 - t1) * a2 + (t - t1) / (t3 - t1) * a3
            c = (t2 - t) / (t2 - t1) * b1 + (t - t1) / (t2 - t1) * b2
            out.append((float(c[0]), float(c[1])))
    if not closed:
        out.append((float(pts[-1][0]), float(pts[-1][1])))
    return out


def ribbon(points, w0, w1=None, taper=0.0, taper_end=None):
    """A brush stroke along a line: a filled shape `w0` wide at the start and `w1` at the end,
    drawn to a point over the first and last `taper` of its length."""
    w1 = w0 if w1 is None else w1
    taper_end = taper if taper_end is None else taper_end
    p = np.array(points, float)
    if len(p) < 2:
        return []
    seg = np.linalg.norm(np.diff(p, axis=0), axis=1)
    s = np.concatenate([[0.0], np.cumsum(seg)])
    total = max(s[-1], 1e-6)
    u = s / total
    width = w0 + (w1 - w0) * u
    if taper > 0:
        width *= np.clip(u / taper, 0, 1) ** 0.6
    if taper_end > 0:
        width *= np.clip((1 - u) / taper_end, 0, 1) ** 0.6
    d = np.gradient(p, axis=0)
    n = np.stack([-d[:, 1], d[:, 0]], 1)
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
    left = p + n * (width / 2)[:, None]
    right = p - n * (width / 2)[:, None]
    return [tuple(q) for q in left] + [tuple(q) for q in right[::-1]]


def shifted(points, dx, dy):
    return [(x + dx, y + dy) for x, y in points]


def scaled(points, sx, sy, about=(0.0, 0.0)):
    return [(about[0] + (x - about[0]) * sx, about[1] + (y - about[1]) * sy) for x, y in points]


def turned(points, degrees, about=(0.0, 0.0)):
    return [turn(x, y, degrees, about) for x, y in points]


# ---------------------------------------------------------------- masks
class Mask:
    """Where a shape is, as an 8-bit picture of its own bounding box (x0, y0 in canvas pixels)."""
    __slots__ = ("a", "x0", "y0")

    def __init__(self, a, x0, y0):
        self.a, self.x0, self.y0 = a, x0, y0

    @property
    def empty(self):
        return self.a.size == 0 or not self.a.any()

    def _aligned(self, other):
        """`other` cut to this mask's box (zero where it is not)."""
        h, w = self.a.shape
        out = np.zeros((h, w), np.uint8)
        x0, y0 = max(self.x0, other.x0), max(self.y0, other.y0)
        x1, y1 = min(self.x0 + w, other.x0 + other.a.shape[1]), min(self.y0 + h, other.y0 + other.a.shape[0])
        if x1 > x0 and y1 > y0:
            out[y0 - self.y0:y1 - self.y0, x0 - self.x0:x1 - self.x0] = \
                other.a[y0 - other.y0:y1 - other.y0, x0 - other.x0:x1 - other.x0]
        return out

    def __and__(self, other):
        return Mask(np.minimum(self.a, self._aligned(other)), self.x0, self.y0)

    def __or__(self, other):
        x0, y0 = min(self.x0, other.x0), min(self.y0, other.y0)
        x1 = max(self.x0 + self.a.shape[1], other.x0 + other.a.shape[1])
        y1 = max(self.y0 + self.a.shape[0], other.y0 + other.a.shape[0])
        box = Mask(np.zeros((y1 - y0, x1 - x0), np.uint8), x0, y0)
        return Mask(np.maximum(box._aligned(self), box._aligned(other)), x0, y0)

    def __sub__(self, other):
        return Mask((self.a.astype(np.uint16) * (255 - self._aligned(other)) // 255).astype(np.uint8), self.x0, self.y0)

    def moved(self, dx, dy):
        """The same shape moved by (dx, dy) canvas pixels."""
        return Mask(self.a, self.x0 + round(dx), self.y0 + round(dy))

    def times(self, alpha):
        return Mask((self.a.astype(np.float32) * alpha).clip(0, 255).astype(np.uint8), self.x0, self.y0)

    def blurred(self, radius):
        """Softened by `radius` canvas pixels (the box grows to make room)."""
        pad = int(radius * 3) + 2
        # (A plain float: Pillow cannot take a numpy number for the radius.)
        img = Image.fromarray(np.pad(self.a, pad)).filter(ImageFilter.GaussianBlur(float(radius)))
        return Mask(np.array(img), self.x0 - pad, self.y0 - pad)

    def grown(self, radius):
        """Larger by `radius` canvas pixels all round."""
        pad = int(radius) + 2
        size = 2 * int(radius) + 1
        img = Image.fromarray(np.pad(self.a, pad)).filter(ImageFilter.MaxFilter(size if size % 2 else size + 1))
        return Mask(np.array(img), self.x0 - pad, self.y0 - pad)


# ---------------------------------------------------------------- the canvas
class Canvas:
    """A picture drawn in units: `left`, `top`, `width` and `height` are in units, and
    `density` is how many saved pixels there are to a unit."""

    def __init__(self, left, top, width, height, density, light=(0.62, -0.78)):
        self.left, self.top, self.density = left, top, density
        self.k = density * SS
        self.W = SS * max(1, round(width * density))
        self.H = SS * max(1, round(height * density))
        self.img = Image.new("RGBA", (self.W, self.H), (0, 0, 0, 0))
        self.m = np.eye(3)
        self._stack = []
        self.clip = None                     # a Mask: while set, nothing is painted outside it
        lx, ly = light
        self.light = (lx / math.hypot(lx, ly), ly / math.hypot(lx, ly))

    # -- where things go
    def push(self, move=(0.0, 0.0), rotate=0.0, about=(0.0, 0.0), scale=(1.0, 1.0)):
        """Everything drawn until pop() is scaled and turned about `about`, then moved."""
        self._stack.append(self.m)
        ax, ay = about
        c, s = math.cos(math.radians(rotate)), math.sin(math.radians(rotate))
        t = np.array([[1, 0, move[0] + ax], [0, 1, move[1] + ay], [0, 0, 1]], float)
        r = np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]], float)
        sc = np.array([[scale[0], 0, 0], [0, scale[1], 0], [0, 0, 1]], float)
        back = np.array([[1, 0, -ax], [0, 1, -ay], [0, 0, 1]], float)
        self.m = self.m @ t @ r @ sc @ back

    def pop(self):
        self.m = self._stack.pop()

    def at(self, x, y):
        """Where the unit point (x, y), as things are placed now, is on the canvas (in units)."""
        v = self.m @ np.array([x, y, 1.0])
        return float(v[0]), float(v[1])

    def px(self, points):
        """Points in units, placed as things are now, in canvas pixels."""
        if not points:
            return []
        p = np.array(points, float)
        p = p @ self.m[:2, :2].T + self.m[:2, 2]
        p = (p - [self.left, self.top]) * self.k
        return [tuple(q) for q in p]

    def units(self, length):
        return length * self.k

    # -- masks
    def mask(self, points):
        """The mask of a filled shape."""
        pts = self.px(points)
        if len(pts) < 3:
            return Mask(np.zeros((0, 0), np.uint8), 0, 0)
        xs, ys = [p[0] for p in pts], [p[1] for p in pts]
        x0, y0 = max(0, int(min(xs)) - 1), max(0, int(min(ys)) - 1)
        x1, y1 = min(self.W, int(max(xs)) + 2), min(self.H, int(max(ys)) + 2)
        if x1 <= x0 or y1 <= y0:
            return Mask(np.zeros((0, 0), np.uint8), x0, y0)
        img = Image.new("L", (x1 - x0, y1 - y0), 0)
        ImageDraw.Draw(img).polygon([(x - x0, y - y0) for x, y in pts], fill=255)
        return Mask(np.array(img), x0, y0)

    def line_mask(self, points, width, closed=False):
        """The mask of a line `width` units wide, with round ends and joins."""
        pts = self.px(points)
        if len(pts) < 2:
            return Mask(np.zeros((0, 0), np.uint8), 0, 0)
        w = max(1.0, self.units(width))
        pad = int(w) + 3
        xs, ys = [p[0] for p in pts], [p[1] for p in pts]
        x0, y0 = max(0, int(min(xs)) - pad), max(0, int(min(ys)) - pad)
        x1, y1 = min(self.W, int(max(xs)) + pad), min(self.H, int(max(ys)) + pad)
        if x1 <= x0 or y1 <= y0:
            return Mask(np.zeros((0, 0), np.uint8), x0, y0)
        img = Image.new("L", (x1 - x0, y1 - y0), 0)
        d = ImageDraw.Draw(img)
        local = [(x - x0, y - y0) for x, y in pts]
        if closed:
            local = local + local[:2]
        d.line(local, fill=255, width=round(w), joint="curve")
        r = w / 2
        for x, y in ([local[0], local[-1]] if not closed else []):
            d.ellipse((x - r, y - r, x + r, y + r), fill=255)
        return Mask(np.array(img), x0, y0)

    # -- painting
    def paint(self, mask, color, alpha=1.0):
        """Lays `color` over the picture where `mask` is (and inside `clip`, if that is set)."""
        if self.clip is not None and not mask.empty:
            mask = mask & self.clip
        if mask.empty:
            return
        h, w = mask.a.shape
        x0, y0 = mask.x0, mask.y0
        cx0, cy0 = max(0, x0), max(0, y0)
        cx1, cy1 = min(self.W, x0 + w), min(self.H, y0 + h)
        if cx1 <= cx0 or cy1 <= cy0:
            return
        a = mask.a[cy0 - y0:cy1 - y0, cx0 - x0:cx1 - x0].astype(np.float32)
        a *= alpha * (color[3] / 255.0 if len(color) > 3 else 1.0)
        layer = np.empty(a.shape + (4,), np.uint8)
        layer[..., 0], layer[..., 1], layer[..., 2] = color[0], color[1], color[2]
        layer[..., 3] = a.clip(0, 255).astype(np.uint8)
        self.img.alpha_composite(Image.fromarray(layer, "RGBA"), (cx0, cy0))

    def gradient(self, mask, c0, c1, p0, p1, alpha=1.0):
        """Lays a colour shading from c0 at the unit point p0 to c1 at p1 over the mask."""
        if self.clip is not None and not mask.empty:
            mask = mask & self.clip
        if mask.empty:
            return
        (ax, ay), (bx, by) = self.px([p0, p1])
        h, w = mask.a.shape
        ys, xs = np.mgrid[0:h, 0:w].astype(np.float32)
        xs += mask.x0
        ys += mask.y0
        dx, dy = bx - ax, by - ay
        t = (((xs - ax) * dx + (ys - ay) * dy) / max(dx * dx + dy * dy, 1e-6)).clip(0, 1)[..., None]
        c0 = np.array(c0[:3], np.float32)
        c1 = np.array(c1[:3], np.float32)
        layer = np.empty((h, w, 4), np.uint8)
        layer[..., :3] = (c0 + (c1 - c0) * t).clip(0, 255).astype(np.uint8)
        layer[..., 3] = (mask.a.astype(np.float32) * alpha).clip(0, 255).astype(np.uint8)
        cx0, cy0 = max(0, mask.x0), max(0, mask.y0)
        cx1, cy1 = min(self.W, mask.x0 + w), min(self.H, mask.y0 + h)
        if cx1 > cx0 and cy1 > cy0:
            part = layer[cy0 - mask.y0:cy1 - mask.y0, cx0 - mask.x0:cx1 - mask.x0]
            self.img.alpha_composite(Image.fromarray(np.ascontiguousarray(part), "RGBA"), (cx0, cy0))

    def stroke(self, points, color, width, closed=False, alpha=1.0):
        """A line through the points, `width` units wide."""
        self.paint(self.line_mask(points, width, closed), color, alpha)

    def fill(self, points, color, line=None, width=3.2, closed_line=True):
        """A filled shape with an outline. Returns its mask."""
        m = self.mask(points)
        self.paint(m, color)
        if line is not None and width > 0:
            self.stroke(points, line, width, closed=closed_line)
        return m

    def brush(self, points, color, w0, w1=None, taper=0.25, taper_end=None, alpha=1.0):
        """A tapered brush stroke along the points (see ribbon())."""
        shape = ribbon(points, w0, w1, taper, taper_end)
        if shape:
            self.paint(self.mask(shape), color, alpha)

    # -- shading, always inside a mask
    def shade(self, mask, color, depth=7.0, alpha=1.0, soft=0.0, away=None):
        """A hard-edged shadow on the side of the shape away from the light: the part of the
        shape that a copy of itself, moved `depth` units towards the light, does not cover."""
        lx, ly = away if away is not None else self.light
        moved = mask.moved(lx * self.units(depth), ly * self.units(depth))
        part = mask - moved
        if soft:
            part = part.blurred(self.units(soft)) & mask
        self.paint(part, color, alpha)

    def rim(self, mask, color, depth=2.6, alpha=0.9, inset=1.2):
        """A thin band of light just inside the edge that faces the light."""
        lx, ly = self.light
        inner = mask.moved(-lx * self.units(inset), -ly * self.units(inset))
        band = (mask & inner) - mask.moved(-lx * self.units(inset + depth), -ly * self.units(inset + depth))
        self.paint(band, color, alpha)

    def soft(self, mask, points, color, blur=8.0, alpha=1.0):
        """A soft-edged patch of colour (a blurred shape), kept inside the mask."""
        m = self.mask(points)
        if m.empty:
            return
        self.paint(m.blurred(self.units(blur)) & mask, color, alpha)

    def within(self, mask, points, color, alpha=1.0):
        """A hard-edged shape of colour, kept inside the mask."""
        self.paint(self.mask(points) & mask, color, alpha)

    def pattern(self, mask, color, spacing, width, angle=0.0, alpha=0.25, offset=0.0):
        """Parallel lines across the mask (a weave or a check), kept inside it."""
        if mask.empty:
            return
        h, w = mask.a.shape
        img = Image.new("L", (w, h), 0)
        d = ImageDraw.Draw(img)
        step = self.units(spacing)
        reach = math.hypot(w, h)
        c, s = math.cos(math.radians(angle)), math.sin(math.radians(angle))
        cx, cy = w / 2, h / 2
        start = -reach + (self.units(offset) % step)
        k = start
        while k < reach:
            x0, y0 = cx + c * k - s * reach, cy + s * k + c * reach
            x1, y1 = cx + c * k + s * reach, cy + s * k - c * reach
            d.line((x0, y0, x1, y1), fill=255, width=max(1, round(self.units(width))))
            k += step
        lines = Mask(np.array(img), mask.x0, mask.y0)
        self.paint(lines & mask, color, alpha)

    # -- the result
    def picture(self):
        """The picture at its saved size, as an RGBA array (averaged down from the canvas)."""
        small = self.img.convert("RGBa").reduce(SS).convert("RGBA")
        return np.array(small)


# ---------------------------------------------------------------- faces
def eye(cv, x, y, rx, ry, kind="open", look=(0.0, 0.0), iris=(70, 110, 160), iris_dark=(30, 44, 80),
        lash=(40, 26, 30), lid=0.0, far=False, white=(255, 255, 255), glint=1.0, slant=0.0, pupil="round"):
    """A big chibi eye centred on (x, y). `kind` is open, wide, half (a knowing look), closed
    (sleeping: a curve down), happy (a curve up) or squint (> <). `lid` lowers the upper lid
    (0 to 1). `far` draws the eye on the far side of a face turned to the right, narrower."""
    sgn = 1 if far else -1                     # which way the outer corner is
    if kind in ("closed", "happy", "squint"):
        if kind == "closed":
            pts = [(x - rx + 2 * rx * i / 12, y + ry * 0.25 + ry * 0.38 * math.sin(math.pi * i / 12)) for i in range(13)]
            cv.brush(pts, lash, rx * 0.30, rx * 0.22, taper=0.15)
            cv.brush([(x + sgn * rx * 0.95, y + ry * 0.30), (x + sgn * rx * 1.25, y + ry * 0.12)], lash, rx * 0.16, 0.0, taper=0)
        elif kind == "happy":
            pts = [(x - rx + 2 * rx * i / 12, y + ry * 0.40 - ry * 0.55 * math.sin(math.pi * i / 12)) for i in range(13)]
            cv.brush(pts, lash, rx * 0.30, rx * 0.30, taper=0.18)
        else:
            s = 1 if far else -1
            pts = [(x + s * rx * 0.8, y - ry * 0.55), (x - s * rx * 0.7, y), (x + s * rx * 0.8, y + ry * 0.55)]
            cv.brush(pts, lash, rx * 0.32, rx * 0.28, taper=0.1)
        return
    grow = 1.12 if kind == "wide" else 1.0
    rx, ry = rx * grow, ry * grow
    top_drop = {"half": 0.42, "wide": -0.05}.get(kind, 0.0) + lid
    # The white of the eye: an egg, flatter at the top where the lid is.
    outline = spline([(x - rx, y + ry * 0.05), (x - rx * 0.78, y - ry * 0.72), (x, y - ry),
                      (x + rx * 0.80, y - ry * 0.70), (x + rx, y + ry * 0.08), (x + rx * 0.62, y + ry * 0.78),
                      (x, y + ry), (x - rx * 0.64, y + ry * 0.76)], n=8)
    outline = turned(outline, slant, (x, y))
    white_m = cv.mask(outline)
    cv.paint(white_m, white)
    # The iris and pupil, moved by where the eye looks, cut to the white.
    lx, ly = look
    ix, iy = x + lx * rx * 0.30, y + ly * ry * 0.22 + ry * 0.06
    irx, iry = rx * 0.80, ry * 0.86
    iris_m = cv.mask(oval(ix, iy, irx, iry)) & white_m
    cv.gradient(iris_m, iris_dark, iris, (ix, iy - iry), (ix, iy + iry * 0.9))
    cv.paint(cv.mask(oval(ix, iy + iry * 0.48, irx * 0.78, iry * 0.40)) & iris_m, mix(iris, (255, 255, 255), 0.30), 0.75)
    if pupil == "slit":
        cv.paint(cv.mask(oval(ix, iy, irx * 0.18, iry * 0.70)) & iris_m, iris_dark)
    else:
        cv.paint(cv.mask(oval(ix, iy - iry * 0.04, irx * 0.46, iry * 0.50)) & iris_m, mix(iris_dark, (0, 0, 0), 0.45))
    # The shadow the upper lid casts.
    cv.paint(cv.mask(oval(x, y - ry * (1.05 - top_drop * 1.6), rx * 1.2, ry * 0.55)) & white_m, mix(iris_dark, white, 0.0), 0.35)
    # Glints.
    if glint > 0:
        cv.paint(cv.mask(oval(ix - irx * 0.36, iy - iry * 0.42, irx * 0.34, iry * 0.26, -20)) & white_m, (255, 255, 255), glint)
        cv.paint(cv.mask(oval(ix + irx * 0.38, iy + iry * 0.42, irx * 0.15, iry * 0.12)) & white_m, (255, 255, 255), 0.9 * glint)
    # The upper lid: a thick lash line, heavier at the outer corner, with a flick.
    lid_y = y - ry * (1.0 - top_drop * 1.6)
    if top_drop > 0.02:
        # A lowered lid covers the top of the eye with skin.
        cover = [(x - rx * 1.15, y - ry * 1.4), (x + rx * 1.15, y - ry * 1.4), (x + rx * 1.15, lid_y + ry * 0.05),
                 (x, lid_y - ry * 0.12), (x - rx * 1.15, lid_y + ry * 0.05)]
        cv.paint(cv.mask(cover) & white_m.grown(cv.units(1.5)), getattr(cv, "skin", (250, 224, 206)))
    top = [(x - rx * 1.02, lid_y + ry * 0.36), (x - rx * 0.62, lid_y + ry * 0.02), (x, lid_y - ry * 0.06),
           (x + rx * 0.62, lid_y + ry * 0.04), (x + rx * 1.04, lid_y + ry * 0.40)]
    top = turned(spline(top, closed=False, n=6), slant, (x, y))
    if far:
        cv.brush(top, lash, rx * 0.16, rx * 0.42, taper=0.25, taper_end=0.0)
        tip = (top[-1][0] + rx * 0.30, top[-1][1] - ry * 0.10)
    else:
        cv.brush(top, lash, rx * 0.42, rx * 0.16, taper=0.0, taper_end=0.25)
        tip = (top[0][0] - rx * 0.30, top[0][1] - ry * 0.10)
    corner = top[-1] if far else top[0]
    cv.brush([corner, tip], lash, rx * 0.22, 0.0, taper=0.0)
    # A light lower lash line.
    low = turned([(x - rx * 0.55, y + ry * 0.90), (x, y + ry * 1.0), (x + rx * 0.55, y + ry * 0.90)], slant, (x, y))
    cv.brush(spline(low, closed=False, n=5), lash, rx * 0.08, rx * 0.08, taper=0.4, alpha=0.55)


def brow(cv, x, y, length, angle, color, width, far=False, arch=0.12):
    """An eyebrow centred on (x, y): `angle` tilts it (positive raises the outer end)."""
    s = 1 if far else -1
    pts = []
    for i in range(7):
        u = i / 6 - 0.5
        px = x + u * length
        py = y - arch * length * (1 - (2 * u) ** 2) * 0.5
        pts.append(turn(px, py, -s * angle, (x, y)))
    cv.brush(pts, color, width, width * 0.55, taper=0.15, taper_end=0.35) if far else \
        cv.brush(pts, color, width * 0.55, width, taper=0.35, taper_end=0.15)


def mouth(cv, x, y, kind, width, line, inside=(150, 54, 62), tongue=(235, 120, 130), teeth=(255, 255, 255),
          fangs=False):
    """A small mouth at (x, y): smile, smirk, grin, open, o, flat, frown, wavy, cat."""
    w = width
    if kind in ("smile", "smirk", "flat", "frown", "cat", "wavy"):
        if kind == "smile":
            pts = [(x - w * 0.5, y - w * 0.12), (x, y + w * 0.16), (x + w * 0.5, y - w * 0.12)]
        elif kind == "smirk":
            pts = [(x - w * 0.45, y + w * 0.05), (x + w * 0.10, y + w * 0.10), (x + w * 0.55, y - w * 0.18)]
        elif kind == "flat":
            pts = [(x - w * 0.38, y), (x + w * 0.38, y + w * 0.02)]
        elif kind == "frown":
            pts = [(x - w * 0.45, y + w * 0.12), (x, y - w * 0.06), (x + w * 0.45, y + w * 0.12)]
        elif kind == "wavy":
            pts = [(x - w * 0.5 + w * i / 6, y + w * 0.08 * (1 if i % 2 else -1)) for i in range(7)]
        else:
            pts = [(x - w * 0.5, y - w * 0.05), (x - w * 0.25, y + w * 0.14), (x, y), (x + w * 0.25, y + w * 0.14), (x + w * 0.5, y - w * 0.05)]
        cv.brush(spline(pts, closed=False, n=6), line, w * 0.10, w * 0.10, taper=0.3)
        if fangs and kind in ("smile", "smirk", "cat"):
            for fx in (x - w * 0.20, x + w * 0.22):
                fy = y + (w * 0.13 if kind == "smile" else w * 0.08)
                cv.fill([(fx - w * 0.09, fy - w * 0.02), (fx + w * 0.09, fy - w * 0.02), (fx, fy + w * 0.20)],
                        teeth, line=line, width=w * 0.05)
        return
    if kind == "o":
        m = cv.fill(oval(x, y + w * 0.08, w * 0.20, w * 0.24), inside, line=line, width=w * 0.09)
        cv.within(m, oval(x, y + w * 0.22, w * 0.14, w * 0.10), tongue)
        return
    # open / grin: a rounded D, darker inside with a tongue, and teeth or fangs along the top.
    depth = 0.55 if kind == "open" else 0.38
    pts = spline([(x - w * 0.5, y - w * 0.08), (x - w * 0.25, y - w * 0.12), (x + w * 0.25, y - w * 0.12),
                  (x + w * 0.5, y - w * 0.08), (x + w * 0.30, y + w * depth * 0.75), (x, y + w * depth),
                  (x - w * 0.30, y + w * depth * 0.75)], n=6)
    m = cv.fill(pts, inside, line=line, width=w * 0.09)
    cv.within(m, oval(x + w * 0.05, y + w * depth * 0.95, w * 0.30, w * 0.20), tongue)
    if kind == "grin":
        cv.within(m, [(x - w * 0.5, y - w * 0.2), (x + w * 0.5, y - w * 0.2), (x + w * 0.5, y + w * 0.06), (x - w * 0.5, y + w * 0.06)], teeth)
    if fangs:
        for fx in (x - w * 0.22, x + w * 0.24):
            cv.within(m, [(fx - w * 0.10, y - w * 0.14), (fx + w * 0.10, y - w * 0.14), (fx, y + w * 0.18)], teeth)


# ---------------------------------------------------------------- limbs
def bend(a, length_a, length_b, target, outward=1):
    """Two-bone reach: where the joint between a limb's two parts goes (an elbow or a knee)
    when its root is at `a` and its end should reach `target`. `outward` picks which way the
    joint bends (+1 or -1). Returns (joint, end): the end is moved in if the target is out of
    reach."""
    ax, ay = a
    tx, ty = target
    dx, dy = tx - ax, ty - ay
    d = math.hypot(dx, dy)
    reach = length_a + length_b
    if d > reach * 0.999:
        k = reach * 0.999 / max(d, 1e-6)
        tx, ty, d = ax + dx * k, ay + dy * k, reach * 0.999
        dx, dy = tx - ax, ty - ay
    d = max(d, abs(length_a - length_b) + 1e-3)
    along = (length_a ** 2 - length_b ** 2 + d * d) / (2 * d)
    up = math.sqrt(max(length_a ** 2 - along ** 2, 0.0))
    ux, uy = dx / d, dy / d
    jx, jy = ax + ux * along - outward * uy * up, ay + uy * along + outward * ux * up
    return (jx, jy), (tx, ty)


def limb(cv, points, width, color, line, line_width=3.0, end_width=None, shade=None, light=None, caps=(True, True)):
    """An arm or a leg as a soft tube through the points (shoulder, elbow, wrist), with its
    outline. `caps` rounds off the start and the end (a sleeve sewn into a coat has no round
    start: it ends in a seam). Returns the tube's mask."""
    end_width = width if end_width is None else end_width
    path = spline(points, closed=False, n=8) if len(points) > 2 else points
    outer = ribbon(path, width + 2 * line_width, end_width + 2 * line_width)
    inner = ribbon(path, width, end_width)
    cv.paint(cv.mask(outer), line)
    m = cv.mask(inner)
    cv.paint(m, color)
    if shade is not None:
        cv.shade(m, shade, depth=width * 0.32)
    if light is not None:
        cv.rim(m, light, depth=width * 0.10, alpha=0.7)
    for (x, y), r, cap in ((path[0], width / 2, caps[0]), (path[-1], end_width / 2, caps[1])):
        if cap:                                # round ends
            cv.paint(cv.mask(oval(x, y, r + line_width, r + line_width, n=24)), line)
            cv.paint(cv.mask(oval(x, y, r, r, n=24)), color)
    return m


def hand(cv, x, y, r, skin, line, shade, kind="round", angle=0.0, line_width=2.6):
    """A mitten hand at (x, y), `r` units across: round, fist, point (a finger out along
    `angle`), open (fingers spread) or hold (curled round something)."""
    if kind == "point":
        finger = [turn(x + r * 0.3, y - r * 0.25, angle, (x, y)), turn(x + r * 1.55, y - r * 0.25, angle, (x, y))]
        cv.paint(cv.line_mask(finger, r * 0.62 + 2 * line_width), line)
        cv.paint(cv.line_mask(finger, r * 0.62), skin)
    if kind == "open":
        for k in (-1, 0, 1):
            f = [turn(x + r * 0.4, y, angle + k * 30, (x, y)), turn(x + r * 1.35, y, angle + k * 30, (x, y))]
            cv.paint(cv.line_mask(f, r * 0.55 + 2 * line_width), line)
            cv.paint(cv.line_mask(f, r * 0.55), skin)
    m = cv.fill(oval(x, y, r, r * 0.92, angle), skin, line=line, width=line_width)
    cv.shade(m, shade, depth=r * 0.45)
    if kind in ("fist", "hold"):
        for k in (-1, 0, 1):
            a, b = turn(x + r * 0.25, y + k * r * 0.32, angle, (x, y)), turn(x + r * 0.70, y + k * r * 0.32, angle, (x, y))
            cv.stroke([a, b], line, line_width * 0.45, alpha=0.6)
    return m


# ---------------------------------------------------------------- effects
def sparkle(cv, x, y, r, color=(255, 255, 255), line=None, alpha=1.0, rot=0.0):
    """A four-pointed star."""
    pts = []
    for i in range(8):
        rr = r if i % 2 == 0 else r * 0.28
        a = math.radians(rot + i * 45 - 90)
        pts.append((x + rr * math.cos(a), y + rr * math.sin(a)))
    m = cv.mask(pts)
    if line is not None:
        cv.paint(m.grown(cv.units(1.2)), line, alpha)
    cv.paint(m, color, alpha)


def note(cv, x, y, size, color, line, alpha=1.0, double=False, tilt=-12.0):
    """A music note (or a pair of them joined by a beam)."""
    cv.push(rotate=tilt, about=(x, y))
    heads = [(x, y)] if not double else [(x - size * 0.45, y + size * 0.1), (x + size * 0.45, y - size * 0.15)]
    for hx, hy in heads:
        m = cv.mask(oval(hx, hy, size * 0.30, size * 0.22, -20))
        cv.paint(m.grown(cv.units(1.4)), line, alpha)
        cv.paint(m, color, alpha)
        stem = [(hx + size * 0.26, hy - size * 0.04), (hx + size * 0.26, hy - size * 0.95)]
        cv.paint(cv.line_mask(stem, size * 0.09 + 2.4), line, alpha)
        cv.paint(cv.line_mask(stem, size * 0.09), color, alpha)
    if double:
        beam = [(heads[0][0] + size * 0.26, heads[0][1] - size * 0.95), (heads[1][0] + size * 0.26, heads[1][1] - size * 0.95)]
        cv.paint(cv.line_mask(beam, size * 0.18 + 2.4), line, alpha)
        cv.paint(cv.line_mask(beam, size * 0.18), color, alpha)
    else:
        flag = spline([(x + size * 0.26, y - size * 0.95), (x + size * 0.55, y - size * 0.70), (x + size * 0.50, y - size * 0.45)], closed=False, n=5)
        cv.paint(cv.line_mask(flag, size * 0.10 + 2.4), line, alpha)
        cv.paint(cv.line_mask(flag, size * 0.10), color, alpha)
    cv.pop()


def puff(cv, x, y, r, color=(236, 232, 244), line=(120, 112, 140), alpha=1.0, seed=0, shade=None):
    """A cartoon cloud of smoke: overlapping round puffs with one outline round them all."""
    blobs = []
    for i in range(7):
        a = 2 * math.pi * (i / 7 + rnd(seed, i) * 0.1)
        d = r * (0.45 + 0.2 * rnd(seed, i + 9))
        blobs.append(oval(x + d * math.cos(a), y + d * math.sin(a) * 0.8, r * (0.42 + 0.18 * rnd(seed, i + 3)),
                          r * (0.38 + 0.16 * rnd(seed, i + 5)), n=28))
    blobs.append(oval(x, y, r * 0.6, r * 0.55, n=28))
    m = None
    for b in blobs:
        bm = cv.mask(b)
        m = bm if m is None else (m | bm)
    cv.paint(m.grown(cv.units(2.2)), line, alpha)
    cv.paint(m, color, alpha)
    if shade is not None:
        cv.shade(m, shade, depth=r * 0.25, alpha=alpha)


def bat(cv, x, y, size, flap, body=(54, 44, 72), wing=(70, 58, 96), inner=(150, 96, 140), line=(28, 20, 40),
        eyes=(255, 214, 90), facing=1, smile=True, asleep=False, upside_down=False):
    """A small, round, friendly bat at (x, y), `size` units across its body. `flap` from -1
    (wings down) to 1 (wings up). `upside_down` hangs it from (x, y), wings folded round it."""
    s = size
    if upside_down:
        # Hanging by its feet from (x, y), wrapped in its wings like a little umbrella.
        for side in (-1, 1):                     # feet gripping whatever it hangs from
            cv.stroke([(x + side * s * 0.10, y), (x + side * s * 0.14, y + s * 0.30)], line, s * 0.10)
        cy = y + s * 0.85
        wrap = spline([(x - s * 0.52, cy - s * 0.42), (x, cy - s * 0.58), (x + s * 0.52, cy - s * 0.42), (x + s * 0.58, cy + s * 0.10),
                       (x + s * 0.34, cy + s * 0.30), (x, cy + s * 0.12), (x - s * 0.34, cy + s * 0.30), (x - s * 0.58, cy + s * 0.10)], n=5)
        m = cv.fill(wrap, wing, line=line, width=s * 0.10)
        cv.shade(m, mix(wing, (0, 0, 0), 0.3), depth=s * 0.2)
        cv.stroke([(x, cy - s * 0.55), (x, cy + s * 0.10)], line, s * 0.05, alpha=0.7)
        # Its head, upside down, peeping out at the bottom.
        hm = cv.fill(oval(x, cy + s * 0.34, s * 0.36, s * 0.32), body, line=line, width=s * 0.09)
        cv.shade(hm, mix(body, (0, 0, 0), 0.3), depth=s * 0.14)
        for side in (-1, 1):
            cv.fill([(x + side * s * 0.10, cy + s * 0.56), (x + side * s * 0.26, cy + s * 0.84), (x + side * s * 0.32, cy + s * 0.50)],
                    body, line=line, width=s * 0.07)
            ex = x + side * s * 0.13
            if asleep:
                cv.brush(spline([(ex - s * 0.07, cy + s * 0.30), (ex, cy + s * 0.27), (ex + s * 0.07, cy + s * 0.30)], closed=False, n=4),
                         eyes, s * 0.05, s * 0.05, taper=0.2)
            else:
                cv.paint(cv.mask(oval(ex, cy + s * 0.30, s * 0.075, s * 0.09)), eyes)
        return
    for side in (-1, 1):
        lift = flap * 0.9
        tip = (x + side * s * 1.65, y - s * 0.55 * lift - s * 0.10)
        mid = (x + side * s * 1.05, y - s * 0.25 * lift - s * 0.55)
        root_hi = (x + side * s * 0.35, y - s * 0.30)
        root_lo = (x + side * s * 0.38, y + s * 0.18)
        scallop = [tip,
                   (x + side * s * 1.30, y + s * 0.08 - s * 0.30 * lift),
                   (x + side * s * 1.12, y - s * 0.05 - s * 0.24 * lift),
                   (x + side * s * 0.86, y + s * 0.30 - s * 0.18 * lift),
                   (x + side * s * 0.66, y + s * 0.14 - s * 0.12 * lift), root_lo]
        pts = [root_hi, mid, tip] + scallop[1:]
        m = cv.fill(pts, wing, line=line, width=s * 0.10)
        cv.within(m, [root_hi, mid, (x + side * s * 0.98, y - s * 0.02 - s * 0.24 * lift), root_lo], inner, alpha=0.55)
        cv.stroke([root_hi, mid, (x + side * s * 1.12, y - s * 0.05 - s * 0.24 * lift)], line, s * 0.05, alpha=0.8)
    m = cv.fill(oval(x, y, s * 0.46, s * 0.42), body, line=line, width=s * 0.10)
    cv.shade(m, mix(body, (0, 0, 0), 0.3), depth=s * 0.18)
    for side in (-1, 1):                         # ears
        cv.fill([(x + side * s * 0.12, y - s * 0.32), (x + side * s * 0.30, y - s * 0.66), (x + side * s * 0.38, y - s * 0.26)],
                body, line=line, width=s * 0.08)
    for side in (-1, 1):
        ex = x + side * s * 0.16 + facing * s * 0.06
        if asleep:
            cv.brush(spline([(ex - s * 0.08, y - s * 0.05), (ex, y - s * 0.01), (ex + s * 0.08, y - s * 0.05)], closed=False, n=4),
                     eyes, s * 0.05, s * 0.05, taper=0.2)
            continue
        cv.paint(cv.mask(oval(ex, y - s * 0.05, s * 0.09, s * 0.11)), eyes)
        cv.paint(cv.mask(oval(ex + s * 0.02, y - s * 0.08, s * 0.035, s * 0.035)), (255, 255, 255))
    if smile:
        mx = x + facing * s * 0.06
        cv.brush(spline([(mx - s * 0.10, y + s * 0.12), (mx, y + s * 0.18), (mx + s * 0.10, y + s * 0.12)], closed=False, n=4),
                 line, s * 0.05, s * 0.05, taper=0.3)
        cv.fill([(mx + s * 0.02, y + s * 0.15), (mx + s * 0.08, y + s * 0.15), (mx + s * 0.05, y + s * 0.24)], (255, 255, 255),
                line=line, width=s * 0.025)


# ---------------------------------------------------------------- animation
def settle(targets, fps, hz, damping, loops):
    """Lets a number chase where it is told to be like something soft on a spring: it starts
    late, overshoots a little and settles. That is what makes a cape swing and hair bounce."""
    out, n = list(targets), len(targets)
    if n == 0:
        return out
    pos, vel, w, steps = float(targets[0]), 0.0, 2 * math.pi * hz, 10
    dt = 1 / fps / steps
    for _ in range(3 if loops else 1):
        for i in range(n):
            for _ in range(steps):
                vel += (-w * w * (pos - targets[i]) - 2 * damping * w * vel) * dt
                pos += vel * dt
            out[i] = pos
    if not loops:                                # a clip that is played once ends where it was told to
        for k in range(1, min(5, n) + 1):
            out[-k] = lerp(targets[-k], out[-k], (k - 1) / 5)
    return out


def follow(poses, fps, loops, springs):
    """Adds follow-through to every pose: `springs` maps a key of the pose to (where its
    target comes from, hz, damping). A target is a function of a pose, so cloth can be told
    to trail behind the body's movement."""
    out = [dict(p) for p in poses]
    for key, (target, hz, damping) in springs.items():
        values = settle([target(p, i) for i, p in enumerate(poses)], fps, hz, damping, loops)
        for p, v in zip(out, values):
            p[key] = v
    return out


def motion(poses, key, fps, loops):
    """How fast a number of the poses changes, per second (for springs driven by movement)."""
    n = len(poses)
    vals = [p.get(key, 0.0) for p in poses]
    out = []
    for i in range(n):
        a = vals[(i - 1) % n] if (loops or i > 0) else vals[i]
        b = vals[(i + 1) % n] if (loops or i < n - 1) else vals[i]
        out.append((b - a) * fps / 2)
    return out


def build_clip(clip, seconds, fps, render, density, loops, prepare=None):
    """Draws one clip. Returns (frames as RGBA arrays, their durations in ms, the anchor in
    canvas pixels before cropping, the canvas size)."""
    count = max(1, int(round(seconds * fps)))
    poses = [clip(i / fps) for i in range(count)]
    if prepare is not None:
        poses = prepare(poses, fps, loops)
    # Each frame ends at a whole number of ms, rounded on the running total, so the clip is
    # exactly as long as it should be and no frame is more than a ms out.
    ends = [round((i + 1) * 1000 / fps) for i in range(count)]
    ends[-1] = round(seconds * 1000)
    frames, durations, start = [], [], 0
    for pose, end in zip(poses, ends):
        frame = render(pose, density)
        if frames and np.array_equal(frames[-1], frame):
            durations[-1] += end - start
        else:
            frames.append(frame)
            durations.append(end - start)
        start = end
    return frames, durations


def crop(frames, anchor):
    """Crops every frame to the box that holds whatever any of them draws (plus a margin),
    and moves the anchor to match."""
    used = np.max([f[..., 3] for f in frames], axis=0) > 0
    ys, xs = np.nonzero(used.any(axis=1))[0], np.nonzero(used.any(axis=0))[0]
    h, w = used.shape
    edge = xs[0] == 0 or ys[0] == 0 or xs[-1] == w - 1 or ys[-1] == h - 1
    x0, y0 = max(int(xs[0]) - 2, 0), max(int(ys[0]) - 2, 0)
    x1, y1 = min(int(xs[-1]) + 3, w), min(int(ys[-1]) + 3, h)
    return [f[y0:y1, x0:x1] for f in frames], [round(anchor[0] - x0, 1), round(anchor[1] - y0, 1)], edge


def save_clip(path, frames, durations, quality=None):
    """Saves the frames as one animated WebP file that repeats for ever, each frame shown for
    its number of ms. Lossless, unless a `quality` (1 to 100) is given: the colours are then
    saved a little lossily, which makes a painted picture several times smaller; how
    see-through each pixel is stays exact either way. A clip of one frame is a still WebP."""
    images = [Image.fromarray(f, "RGBA") for f in frames]
    how = dict(lossless=True, quality=100) if quality is None else dict(lossless=False, quality=quality, alpha_quality=100)
    if len(images) == 1:
        images[0].save(path, method=6, exact=False, **how)
    else:
        images[0].save(path, save_all=True, append_images=images[1:], duration=durations, loop=0, method=4, **how)


def build_pack(pack, name, clips, render, view, base_density, standing_pose, target_height,
               prepare=None, only=(), sheet=None, quality=None, facing="right"):
    """Draws every clip of a character and writes it into the folder `pack` as DeskDancer
    reads it: one animated WebP file for each clip (idle.webp, walk.webp, dance_spin.webp...),
    with its frame timings inside the file, and character.json.

    clips: key -> (menu name or None, clip function, seconds, frames a second, density factor)
           (a density factor below 1 saves the clip at fewer pixels, and character.json tells
           the app to draw it that much larger: long animations then take less memory)
    render(pose, density) -> RGBA array of the whole view
    view: (left, top, width, height) of the scene in units (the feet are at 0, 0)
    target_height: how tall the character standing still is on screen, in pixels at 100%
    quality: None saves the clips losslessly; 1 to 100 saves their colours lossily (see
             save_clip), for painted pictures
    facing: which way the character looks in its frames, "right" or "left" (the app mirrors
            the frames when it walks the other way)
    sheet: a path to save a page with ten frames of every clip built, to look at
    """
    manifest_path = pack / "character.json"
    old = json.loads(manifest_path.read_text()) if manifest_path.exists() else {"clips": {}}
    manifest = {"name": name, "height": old.get("height", target_height), "facing": facing,
                "removeBackground": False, "clips": {}}
    left, top = view[0], view[1]
    rows_for_sheet = []
    for key, (menu, clip, seconds, fps, factor) in clips.items():
        if only and key not in only:
            if key in old.get("clips", {}):
                manifest["clips"][key] = old["clips"][key]
            continue
        density = base_density * factor
        frames, durations = build_clip(clip, seconds, fps, render, density, loops=True, prepare=prepare)
        anchor = (-left * density, -top * density)
        frames, anchor, edge = crop(frames, anchor)
        if edge:
            print(f"note: {key} reaches the edge of the picture, so something in it is cut off")
        file = pack / f"{key}.webp"
        save_clip(file, frames, durations, quality)
        entry = {"file": file.name, "anchor": anchor}
        if abs(factor - 1.0) > 1e-6:
            entry["scale"] = round(1.0 / factor, 4)
        if menu:
            entry["name"] = menu
        manifest["clips"][key] = entry
        if key == "idle":
            # The app makes the idle clip, at its tallest, `height` pixels high; the character
            # standing still is to be `target_height` of them.
            standing = render(standing_pose, density)[..., 3].any(axis=1).sum()
            manifest["height"] = round(target_height * (frames[0].shape[0] - 4) / standing)
        rows_for_sheet.append((key, frames))
        mb = sum(f.shape[0] * f.shape[1] * 4 for f in frames) / 2 ** 20
        print(f"{file.name}: {len(frames)} frames of {frames[0].shape[1]}x{frames[0].shape[0]}, "
              f"{sum(durations) / 1000:.2f} s, {file.stat().st_size // 1024} KB, {mb:.0f} MB unpacked")
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n")
    if sheet is not None and rows_for_sheet:
        cell, per = 220, 10
        page = Image.new("RGBA", (per * cell, len(rows_for_sheet) * cell), (40, 44, 64, 255))
        for r, (_, frames) in enumerate(rows_for_sheet):
            for c in range(per):
                thumb = Image.fromarray(frames[min(len(frames) - 1, c * len(frames) // per)], "RGBA")
                thumb.thumbnail((cell - 6, cell - 6), Image.LANCZOS)
                page.alpha_composite(thumb, (c * cell + (cell - thumb.width) // 2, r * cell + (cell - thumb.height) // 2))
        page.save(sheet)
    return manifest


# ---------------------------------------------------------------- the picture for the README

SHOWCASE_FONTS = ("/usr/share/fonts/opentype/inter/Inter-Regular.otf", "Inter-Regular.otf",
                  "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "DejaVuSans.ttf", "Arial.ttf")


def showcase(path, panels, clips, render, view, standing_pose, prepare=None, tall=300):
    """Draws the picture of a character shown in the README: a moment from each of several
    clips side by side on a floor, each named underneath, like the pictures of the other
    characters in docs/.

    panels: (label, clip key, the moment to show in seconds, ring colour); a ring colour puts
            the mate on a glowing ring, as for a dance; None gives it a shadow instead, and
            False leaves the floor bare (for a moment when nobody is standing there)
    clips:  the character's clip table, as for build_pack
    render, view, standing_pose, prepare: as for build_pack
    tall:   how tall the character standing still is drawn, in pixels
    """
    standing = int(render(standing_pose, 1.0)[..., 3].any(axis=1).sum())
    density = tall / standing
    height = tall + 360
    floor = height - 92
    poses = []
    for label, key, moment, ring in panels:
        _, clip, seconds, fps, _ = clips[key]
        count = max(1, int(round(seconds * fps)))
        sequence = [clip(i / fps) for i in range(count)]
        if prepare is not None:
            sequence = prepare(sequence, fps, True)
        pose = sequence[min(count - 1, int(round(moment * fps)))]
        frame = Image.fromarray(render(pose, density), "RGBA")
        # The ring or shadow goes under the character, wherever in the scene it has gone.
        poses.append((label, frame, frame.getbbox(), ring, pose.get("x", 0.0) * density))
    feet_x = -view[0] * density
    # Room for the pose, and for the ring under its feet (which need not be under its middle).
    widths = [int(max(300, box[2] - box[0] + 60,
                      0 if ring is False else 2 * (abs(feet_x + moved - (box[0] + box[2]) / 2) + 170)))
              for _, _, box, ring, moved in poses]

    page = Image.new("RGBA", (sum(widths), height))
    top, bottom = np.array((27, 29, 58)), np.array((46, 42, 92))
    ramp_ = np.linspace(0.0, 1.0, height)[:, None, None]
    page.paste(Image.fromarray((top + (bottom - top) * ramp_).repeat(page.width, axis=1).astype(np.uint8), "RGB"))
    font = None
    for name in SHOWCASE_FONTS:
        try:
            font = ImageFont.truetype(name, 18)
            break
        except OSError:
            continue
    font = font or ImageFont.load_default(18)

    x = 0
    for (label, frame, box, ring, moved), width in zip(poses, widths):
        # The feet are at the origin of the scene; the pose is centred in its panel.
        left = x + (width - (box[2] - box[0])) // 2 - box[0]
        under = left + feet_x + moved
        floor_layer = Image.new("RGBA", (width * SS, 120 * SS))
        draw = ImageDraw.Draw(floor_layer)
        cx, cy = (under - x) * SS, 60 * SS

        def ellipse(w, h, **style):
            draw.ellipse((cx - w * SS / 2, cy - h * SS / 2, cx + w * SS / 2, cy + h * SS / 2), **style)
        if ring is None:
            ellipse(210, 38, fill=(14, 12, 34, 150))
        elif ring is not False:
            soft = tuple(int(c + (255 - c) * 0.35) for c in ring)
            ellipse(320, 66, fill=soft + (70,))
            ellipse(214, 44, fill=tuple(int(c * 0.6) for c in ring) + (150,), outline=soft + (200,), width=4 * SS)
        floor_layer = floor_layer.resize((width, 120), Image.LANCZOS)
        page.alpha_composite(floor_layer, (x, floor - 60))
        page.alpha_composite(frame, (int(round(left)), int(round(floor + view[1] * density))))
        ImageDraw.Draw(page).text((x + 20, height - 40), label, font=font, fill=(255, 255, 255, 255))
        x += width
    page.convert("RGB").save(path, optimize=True)
    print(f"{path}: {page.width}x{page.height}")

