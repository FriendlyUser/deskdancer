"""Tools for picture puppets: a finished picture of a character, cut into parts, and the parts
moved, turned, bent and painted over, frame by frame.

Used by the script that makes Biscuit (make_frames.py, next to it), whose look is a picture
supplied by the app's author. It comes from the author's other app, where the characters are
called buddies. A puppet starts from its picture:

1. *Cut.* Masks say which pixels of the picture belong to which part (the head, an arm, a cape):
   from polygons, from flooding a patch of flat colour, from a colour, and combined
   (`mask_polygon`, `mask_flood`, `mask_colour`, `figure_mask`, `grow`, `shrink`, `feather`).
   What a part covered is painted in underneath (`fill_in`), so nothing is missing when it moves.
2. *Rig.* Each `Part` keeps its place in the picture and a pivot. A pose is a matrix for each
   part (`move`, `turn`, `scale`, `shear`, joined with @), parents before children, and bends for
   soft things such as capes, scarves and hair (`Part.bent`, `Part.warped`).
3. *Draw.* A `Scene` puts the parts down in order, back to front, and gives the frame that
   chibi_art.build_pack wants. `Paint` draws new bits to lay over a part: eyelids, an open
   mouth, a trail of light.

Everything is measured in the picture's own pixels ("units"), from its top-left corner.
`Scene` is told where the feet are, and that point becomes the anchor of every frame.
Needs numpy and Pillow, like the other kits.
"""

import math

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

# ---------------------------------------------------------------------------- pictures


def load(path):
    """The picture at `path`, as an RGBA image."""
    return Image.open(path).convert("RGBA")


def as_array(image):
    """An RGBA image as numbers from 0 to 1, shape (height, width, 4)."""
    return np.asarray(image.convert("RGBA"), dtype=np.float32) / 255.0


def as_image(array):
    """The other way: numbers from 0 to 1 (height, width, 4) as an RGBA image."""
    return Image.fromarray(np.clip(np.rint(array * 255.0), 0, 255).astype(np.uint8), "RGBA")


def blur(array, radius):
    """A soft blur of a 2D or 3D array of numbers (three box blurs, which is close to a
    Gaussian one of about `radius` pixels)."""
    r = int(round(radius))
    if r < 1:
        return array.astype(np.float32)
    out = array.astype(np.float64)
    for axis in (0, 1):
        for _ in range(3):
            pad = [(0, 0)] * out.ndim
            pad[axis] = (r + 1, r)
            c = np.cumsum(np.pad(out, pad, mode="edge"), axis=axis)
            n = out.shape[axis]
            hi = np.take(c, np.arange(2 * r + 1, 2 * r + 1 + n), axis=axis)
            lo = np.take(c, np.arange(0, n), axis=axis)
            out = (hi - lo) / (2 * r + 1)
    return out.astype(np.float32)


# ------------------------------------------------------------------------------- masks
# A mask is a 2D array the size of the picture: 1 where a pixel belongs, 0 where it does not,
# and in between along a soft edge.


def mask_polygon(size, points, soft=0.0):
    """The inside of a polygon. `size` is (width, height); `soft` blurs its edge."""
    image = Image.new("L", (size[0] * 2, size[1] * 2), 0)
    ImageDraw.Draw(image).polygon([(x * 2, y * 2) for x, y in points], fill=255)
    mask = np.asarray(image.resize(size, Image.BOX), dtype=np.float32) / 255.0
    return feather(mask, soft) if soft > 0 else mask


def flood(allowed, seeds):
    """The pixels of the yes/no array `allowed` that can be reached from the seeds (a list of
    (x, y) points), going up, down and sideways. `figure_mask` and `mask_flood` are built on
    it; use it yourself when "close to one colour" is not what tells the background from the
    figure (Lark's script says which pixels may be background by how much green they have)."""
    # (A copy, because an image made straight from an array cannot be written to.)
    image = Image.fromarray((allowed * 255).astype(np.uint8), "L").copy()
    h, w = allowed.shape
    for x, y in seeds:
        x, y = int(min(max(x, 0), w - 1)), int(min(max(y, 0), h - 1))
        if image.getpixel((x, y)) == 255:
            ImageDraw.floodfill(image, (x, y), 128)
    return np.asarray(image) == 128


def mask_colour(picture, colour, tolerance):
    """Every pixel within `tolerance` (0 to 255, the largest difference in any channel) of a
    colour."""
    rgb = np.asarray(picture.convert("RGB"), dtype=np.int16)
    return (np.abs(rgb - np.array(colour[:3], dtype=np.int16)).max(axis=2) <= tolerance).astype(np.float32)


def mask_flood(picture, seeds, tolerance, within=None):
    """A patch of nearly flat colour: the pixels joined to a seed point whose colour is within
    `tolerance` of that seed's. `seeds` is one (x, y) or a list of them. `within`, a mask, keeps
    the flood inside it."""
    if isinstance(seeds[0], (int, float)):
        seeds = [seeds]
    rgb = np.asarray(picture.convert("RGB"), dtype=np.int16)
    out = np.zeros(rgb.shape[:2], dtype=bool)
    for x, y in seeds:
        allowed = np.abs(rgb - rgb[int(y), int(x)]).max(axis=2) <= tolerance
        if within is not None:
            allowed &= within > 0.5
        out |= flood(allowed, [(x, y)])
    return out.astype(np.float32)


def figure_mask(picture, tolerance=24, background=None, seeds=None):
    """The figure in a picture with a plain background: everything that cannot be reached from
    the corners through pixels within `tolerance` of the background colour (the colour of the
    top-left corner, unless given).

    Look at the result before trusting it. On a near-black background the figure's own dark
    lines, hair and clothes are within the tolerance too, a JPEG leaves a row of pixels darker
    than the background beside every line, a floor shadow may or may not go, and white fur on
    white paper has only the faintest line to stop at: each of the characters made with this kit
    mends the mask in its own script (see `flood`)."""
    rgb = np.asarray(picture.convert("RGB"), dtype=np.int16)
    h, w = rgb.shape[:2]
    if background is None:
        background = rgb[2, 2]
    allowed = np.abs(rgb - np.array(background[:3], dtype=np.int16)).max(axis=2) <= tolerance
    if seeds is None:
        seeds = [(2, 2), (w - 3, 2), (2, h - 3), (w - 3, h - 3), (w // 2, 2), (2, h // 2), (w - 3, h // 2)]
    return (~flood(allowed, seeds)).astype(np.float32)


def grow(mask, radius):
    """The mask, `radius` pixels fatter."""
    r = int(round(radius))
    if r < 1:
        return mask
    image = Image.fromarray(np.clip(mask * 255, 0, 255).astype(np.uint8), "L")
    for _ in range(r // 3):
        image = image.filter(ImageFilter.MaxFilter(7))
    if r % 3:
        image = image.filter(ImageFilter.MaxFilter(2 * (r % 3) + 1))
    return np.asarray(image, dtype=np.float32) / 255.0


def shrink(mask, radius):
    """The mask, `radius` pixels thinner."""
    return 1.0 - grow(1.0 - mask, radius)


def feather(mask, radius):
    """The mask with its edge softened over about `radius` pixels. It softens inwards as much
    as outwards, so the part is a little see-through just inside its edge: right for something
    laid on top of another part, wrong for the edge of the whole figure or for two parts that
    meet (keep those masks solid, and add the soft pixel outside them)."""
    return np.clip(blur(mask, radius), 0.0, 1.0)


def fill_in(picture, known, reach=(2, 4, 8, 16, 32, 64)):
    """Paints what is missing: every pixel outside the mask `known` takes the colour of the
    known pixels nearest it, blended. For what a part covered (the body under an arm, the hood
    behind a sword); details there, such as a line or a fold, are painted on top afterwards.

    Every known pixel counts, dark lines and neighbouring parts included, so give it only the
    pixels the patch should take after; and a pixel further than the largest `reach` from
    anything known keeps the picture's own colour, so work on a crop round the patch."""
    data = as_array(picture)
    rgb = data[..., :3].copy()
    have = (known > 0.5).astype(np.float32)
    filled = have > 0.5
    for r in reach:
        if filled.all():
            break
        weight = blur(have, r)
        colour = blur(data[..., :3] * have[..., None], r)
        ok = (weight > 0.02) & ~filled
        rgb[ok] = colour[ok] / weight[ok, None]
        filled |= ok
    out = np.concatenate([rgb, np.ones_like(data[..., :1])], axis=2)
    return as_image(out)


# -------------------------------------------------------------------------- transforms
# 3 x 3 matrices that move points of the picture. A @ B does B first, then A, so a child's
# matrix is parent @ own. Angles are in degrees, clockwise on the screen.


def identity():
    return np.eye(3)


def move(dx, dy):
    m = np.eye(3)
    m[0, 2], m[1, 2] = dx, dy
    return m


def turn(degrees, about=(0.0, 0.0)):
    a = math.radians(degrees)
    c, s = math.cos(a), math.sin(a)
    m = np.array([[c, -s, 0.0], [s, c, 0.0], [0.0, 0.0, 1.0]])
    return move(about[0], about[1]) @ m @ move(-about[0], -about[1])


def scale(sx, sy=None, about=(0.0, 0.0)):
    m = np.diag([sx, sx if sy is None else sy, 1.0])
    return move(about[0], about[1]) @ m @ move(-about[0], -about[1])


def shear(kx, ky=0.0, about=(0.0, 0.0)):
    """Leans things over: a point `d` below `about` moves kx * d sideways (and ky likewise)."""
    m = np.array([[1.0, kx, 0.0], [ky, 1.0, 0.0], [0.0, 0.0, 1.0]])
    return move(about[0], about[1]) @ m @ move(-about[0], -about[1])


def apply(matrix, point):
    """Where a matrix sends a point."""
    x, y = point
    return (float(matrix[0, 0] * x + matrix[0, 1] * y + matrix[0, 2]),
            float(matrix[1, 0] * x + matrix[1, 1] * y + matrix[1, 2]))


def _coefficients(matrix):
    """What Pillow's affine transform wants: where each pixel of the result comes from."""
    inv = np.linalg.inv(matrix)
    return (inv[0, 0], inv[0, 1], inv[0, 2], inv[1, 0], inv[1, 1], inv[1, 2])


# ------------------------------------------------------------------------------- parts


class Part:
    """A piece of the picture: an RGBA image, where its top-left corner sits in the picture
    (`origin`), and the point it turns about (`pivot`, in the picture's units)."""

    def __init__(self, image, origin=(0, 0), pivot=None, name=""):
        self.image = image.convert("RGBA")
        self.origin = (float(origin[0]), float(origin[1]))
        self.pivot = (self.origin[0] + image.width / 2, self.origin[1] + image.height / 2) if pivot is None else pivot
        self.name = name
        self._reduced = {}

    @classmethod
    def cut(cls, picture, mask, pivot=None, pad=3, name=""):
        """The pixels of `picture` that `mask` covers, cropped to what is there."""
        data = as_array(picture)
        data[..., 3] *= np.clip(mask, 0.0, 1.0)
        ys, xs = np.nonzero(data[..., 3] > 0.004)
        if len(xs) == 0:
            raise ValueError(f"the mask for '{name}' covers nothing")
        h, w = mask.shape
        x0, y0 = max(int(xs.min()) - pad, 0), max(int(ys.min()) - pad, 0)
        x1, y1 = min(int(xs.max()) + pad + 1, w), min(int(ys.max()) + pad + 1, h)
        return cls(as_image(data[y0:y1, x0:x1]), (x0, y0), pivot, name)

    @property
    def box(self):
        """(left, top, right, bottom) in the picture."""
        return (self.origin[0], self.origin[1], self.origin[0] + self.image.width, self.origin[1] + self.image.height)

    def with_image(self, image, origin=None):
        """The same part with another image (same pivot and name)."""
        return Part(image, self.origin if origin is None else origin, self.pivot, self.name)

    def over(self, other):
        """This part with `other` (a Part or a Paint) laid on top, where it overlaps."""
        top = other.part() if isinstance(other, Paint) else other
        image = self.image.copy()
        dx, dy = int(round(top.origin[0] - self.origin[0])), int(round(top.origin[1] - self.origin[1]))
        layer = Image.new("RGBA", image.size, (0, 0, 0, 0))
        layer.paste(top.image, (dx, dy))
        return self.with_image(Image.alpha_composite(image, layer))

    def tinted(self, multiply=(1.0, 1.0, 1.0), add=(0.0, 0.0, 0.0), alpha=1.0):
        """The part with its colours multiplied and shifted (each 0 to 1), and faded by `alpha`."""
        data = as_array(self.image)
        data[..., :3] = np.clip(data[..., :3] * np.array(multiply) + np.array(add), 0.0, 1.0)
        data[..., 3] *= alpha
        return self.with_image(as_image(data))

    def warped(self, source, pad=0, cells=14):
        """The part pulled out of shape. `source(x, y)` says, for a point of the result, which
        point of the part as it is its colour comes from (both in the picture's units). `pad`
        makes room round the part for whatever moves outside its box."""
        w, h = self.image.width + 2 * pad, self.image.height + 2 * pad
        ox, oy = self.origin[0] - pad, self.origin[1] - pad
        nx, ny = max(2, -(-w // max(1, w // cells))), max(2, -(-h // max(1, h // cells)))
        xs = [round(i * w / nx) for i in range(nx + 1)]
        ys = [round(j * h / ny) for j in range(ny + 1)]
        at = [[source(ox + x, oy + y) for x in xs] for y in ys]
        mesh = []
        for j in range(ny):
            for i in range(nx):
                quad = []
                for jj, ii in ((j, i), (j + 1, i), (j + 1, i + 1), (j, i + 1)):  # NW, SW, SE, NE
                    quad += [at[jj][ii][0] - self.origin[0], at[jj][ii][1] - self.origin[1]]
                mesh.append(((xs[i], ys[j], xs[i + 1], ys[j + 1]), quad))
        image = self.image.transform((w, h), Image.MESH, mesh, resample=Image.BICUBIC)
        return self.with_image(image, (ox, oy))

    def bent(self, dx=0.0, dy=0.0, start=None, length=None, power=2.0, along="y", pad=None):
        """The part bent like something hanging or sticking out: fixed at `start` (a height, or
        with along="x" a distance across; the pivot's by default) and pushed over by up to
        (dx, dy) at `length` further on, more and more the further from the fixed end. For
        capes, scarf ends, locks of hair, feathers, tassels."""
        axis = 1 if along == "y" else 0
        fixed = self.pivot[axis] if start is None else start
        if length is None:
            far = self.box[3] if along == "y" else self.box[2]
            near = self.box[1] if along == "y" else self.box[0]
            length = max(far - fixed, fixed - near, 1.0)
            if far - fixed < fixed - near:
                length = -length  # it sticks up (or to the left) of where it is held

        def source(x, y):
            t = ((y if axis == 1 else x) - fixed) / length
            t = min(max(t, 0.0), 1.5) ** power
            return (x - dx * t, y - dy * t)

        room = int(math.ceil(max(abs(dx), abs(dy)) * 1.5 ** power)) + 2 if pad is None else pad
        return self.warped(source, pad=room)

    def _at(self, work):
        """The image made smaller for drawing at `work` output pixels a unit, and how much
        smaller it really came out across and down."""
        if work >= 1.0:
            return self.image, 1.0, 1.0
        key = round(work, 4)
        if key not in self._reduced:
            w = max(1, int(round(self.image.width * work)))
            h = max(1, int(round(self.image.height * work)))
            self._reduced[key] = (self.image.resize((w, h), Image.LANCZOS), w / self.image.width, h / self.image.height)
        return self._reduced[key]


class Paint:
    """A sheet to draw on, laid over part of the picture: for eyelids, mouths, tears, trails.
    `box` is (left, top, right, bottom) in the picture's units. Colours are (r, g, b) or
    (r, g, b, a), 0 to 255. Drawn several times larger and averaged down, for smooth edges."""

    def __init__(self, box, smooth=4):
        self.box = tuple(float(v) for v in box)
        self.k = smooth
        w = max(1, int(math.ceil(self.box[2] - self.box[0])))
        h = max(1, int(math.ceil(self.box[3] - self.box[1])))
        self.size = (w, h)
        self.image = Image.new("RGBA", (w * smooth, h * smooth), (0, 0, 0, 0))

    def _xy(self, points):
        return [((x - self.box[0]) * self.k, (y - self.box[1]) * self.k) for x, y in points]

    def _layer(self, draw_it, alpha):
        layer = Image.new("RGBA", self.image.size, (0, 0, 0, 0))
        draw_it(ImageDraw.Draw(layer))
        if alpha < 1.0:
            layer.putalpha(layer.getchannel("A").point(lambda v: int(v * alpha)))
        self.image = Image.alpha_composite(self.image, layer)

    def polygon(self, points, fill, alpha=1.0):
        self._layer(lambda d: d.polygon(self._xy(points), fill=tuple(fill)), alpha)
        return self

    def line(self, points, fill, width, alpha=1.0, closed=False):
        pts = self._xy(list(points) + ([points[0]] if closed else []))
        w = max(1, int(round(width * self.k)))

        def draw_it(d):
            d.line(pts, fill=tuple(fill), width=w, joint="curve")
            r = w / 2
            for x, y in (pts[0], pts[-1]):  # round ends
                d.ellipse((x - r, y - r, x + r, y + r), fill=tuple(fill))

        self._layer(draw_it, alpha)
        return self

    def ellipse(self, cx, cy, rx, ry, fill, alpha=1.0, turn_by=0.0, steps=48):
        pts = []
        a = math.radians(turn_by)
        for i in range(steps):
            t = 2 * math.pi * i / steps
            x, y = rx * math.cos(t), ry * math.sin(t)
            pts.append((cx + x * math.cos(a) - y * math.sin(a), cy + x * math.sin(a) + y * math.cos(a)))
        return self.polygon(pts, fill, alpha)

    def soften(self, radius):
        """Blurs everything drawn so far (for soft shadows and glows)."""
        self.image = self.image.filter(ImageFilter.GaussianBlur(radius * self.k))
        return self

    def part(self, pivot=None, name=""):
        return Part(self.image.resize(self.size, Image.LANCZOS), (self.box[0], self.box[1]), pivot, name)


# ------------------------------------------------------------------------------- frames


class Scene:
    """One frame being put together. `view` is (left, top, width, height) in units measured
    from the feet (so the top is negative), `density` how many pixels of the frame one unit
    takes, and `feet` the point of the picture that stands on the floor. Draw the parts back to
    front, then take `picture()`: the RGBA array chibi_art.build_pack asks of `render`."""

    def __init__(self, view, density, feet, smooth=2):
        self.view, self.density, self.feet, self.k = view, density, feet, smooth
        self.work = density * smooth
        self.size = (max(1, int(round(view[2] * density))), max(1, int(round(view[3] * density))))
        self.canvas = Image.new("RGBA", (self.size[0] * smooth, self.size[1] * smooth), (0, 0, 0, 0))
        self._to_canvas = scale(self.work) @ move(-feet[0] - view[0], -feet[1] - view[1])

    def draw(self, part, matrix=None, alpha=1.0):
        """Puts a part down, moved by `matrix` (the picture's units; none leaves it where it is
        in the picture)."""
        if isinstance(part, Paint):
            part = part.part()
        image, rx, ry = part._at(self.work)
        m = self._to_canvas @ (identity() if matrix is None else matrix) @ move(*part.origin) @ scale(1.0 / rx, 1.0 / ry)
        if abs(m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) < 1e-12:
            return  # squeezed to nothing (a card turn seen edge-on, a thing shrunk away): nothing to draw
        w, h = image.size
        corners = m @ np.array([[0, w, w, 0], [0, 0, h, h], [1, 1, 1, 1]], dtype=float)
        x0 = max(int(math.floor(corners[0].min())) - 1, 0)
        y0 = max(int(math.floor(corners[1].min())) - 1, 0)
        x1 = min(int(math.ceil(corners[0].max())) + 1, self.canvas.width)
        y1 = min(int(math.ceil(corners[1].max())) + 1, self.canvas.height)
        if x1 <= x0 or y1 <= y0:
            return
        piece = image.transform((x1 - x0, y1 - y0), Image.AFFINE, _coefficients(move(-x0, -y0) @ m), resample=Image.BICUBIC)
        if alpha < 1.0:
            piece.putalpha(piece.getchannel("A").point(lambda v: int(v * alpha)))
        self.canvas.alpha_composite(piece, (x0, y0))

    def place(self, array, alpha=1.0):
        """Lays a whole frame of the same view and density on top: an RGBA array from another
        Scene, or from a chibi_art.Canvas of the same view (its `picture()`), for things drawn
        from shapes: props, sparkles, music notes."""
        layer = Image.fromarray(array, "RGBA").resize(self.canvas.size, Image.BICUBIC)
        if alpha < 1.0:
            layer.putalpha(layer.getchannel("A").point(lambda v: int(v * alpha)))
        self.canvas.alpha_composite(layer)

    def picture(self):
        out = np.array(self.canvas.reduce(self.k))
        out[out[..., 3] == 0] = 0
        return out
