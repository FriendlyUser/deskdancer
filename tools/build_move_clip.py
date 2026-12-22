#!/usr/bin/env python3
"""Converts a 2x2 chroma-keyed sprite sheet into a lossless animated WebP clip for DeskDancer.

Uses outline-preserving soft key-excess alpha keying (no harsh binary erosion), enclosed
key-pocket removal, optional preservation of nearby non-key VFX pieces (stars, bubbles,
leaves, petals, flames, sparks, dust), nearest-interior color decontamination, and
idle-height normalization matched to characters/<slug>/idle.webp.

Examples:
    python3 tools/build_move_clip.py snorlax action_body_slam sheet.jpg --key green --mode single --durations 150,150,260,200 --loop 1 --name "Body Slam"
    python3 tools/build_move_clip.py bulbasaur dance_vine_whip sheet.jpg --key magenta --durations 140,140,140,140 --loop 0 --name "Vine Whip Groove"
    python3 tools/build_move_clip.py bulbasaur dance_petal_breeze sheet.jpg --key blue --durations 140,140,140,140 --loop 0 --name "Petal Breeze Shimmy"
"""
import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageSequence
from scipy import ndimage

REPO_ROOT = Path(__file__).resolve().parent.parent
CANVAS_SIZE = 512
MAX_CONTENT_SPAN = 496


def key_metrics(rgb: np.ndarray, key: str) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Returns (key_excess, is_key, is_strong_key) for green, magenta, or blue chroma."""
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    if key == "green":
        excess = g - np.maximum(r, b)
        is_key = (g > 110.0) & (excess > 40.0)
        strong = (g > 95.0) & (excess > 42.0)
    elif key == "magenta":
        excess = np.minimum(r, b) - g
        is_key = (r > 120.0) & (b > 120.0) & (excess > 40.0)
        strong = (r > 100.0) & (b > 100.0) & (excess > 45.0)
    elif key == "blue":
        excess = b - np.maximum(r, g)
        is_key = (b > 120.0) & (excess > 42.0)
        strong = (b > 100.0) & (excess > 48.0)
    else:
        raise ValueError(f"Unsupported key color: {key}")
    return excess, is_key, strong


def despill_rgb(rgb: np.ndarray, excess: np.ndarray, key: str, mask: np.ndarray) -> np.ndarray:
    out = rgb.copy()
    r, g, b = out[..., 0], out[..., 1], out[..., 2]
    if key == "green":
        cap = np.maximum(r, b)
        out[..., 1] = np.where(mask & (g > cap), cap, g)
    elif key == "magenta":
        # Clamp excess red/blue symmetrically toward green on the edge band.
        target = g + np.maximum(0.0, np.minimum(excess, 4.0))
        clamp_m = mask & (excess > 4.0)
        out[..., 0] = np.where(clamp_m & (r > target), target, r)
        out[..., 2] = np.where(clamp_m & (b > target), target, b)
    elif key == "blue":
        cap = np.maximum(r, g)
        out[..., 2] = np.where(mask & (b > cap), cap, b)
    return out


def key_cell(cell_rgb: np.ndarray, key: str, keep_vfx: bool, despill_interior: bool = False, fill_holes: bool = True) -> Image.Image:
    arr = cell_rgb.astype(np.float32)
    h, w, _ = arr.shape
    excess, is_key, strong = key_metrics(arr, key)

    lab, _ = ndimage.label(is_key)
    border = set(np.unique(np.concatenate([lab[0, :], lab[-1, :], lab[:, 0], lab[:, -1]]))) - {0}
    bg_region = np.isin(lab, list(border))
    bg_mask = bg_region | strong

    raw_fg = ~bg_mask
    flab, fn = ndimage.label(raw_fg)
    if fn == 0:
        raise RuntimeError("Empty cell after chroma keying")
    sizes = ndimage.sum(raw_fg, flab, range(1, fn + 1))
    largest = int(np.argmax(sizes)) + 1

    if keep_vfx:
        dist_main = ndimage.distance_transform_edt(flab != largest)
        objs = ndimage.find_objects(flab)
        keep_ids = [largest]
        for i in range(1, fn + 1):
            if i == largest or sizes[i - 1] < 24:
                continue
            sl = objs[i - 1]
            if sl is None:
                continue
            if sl[0].start == 0 or sl[1].start == 0 or sl[0].stop >= h or sl[1].stop >= w:
                continue
            comp = flab[sl] == i
            if dist_main[sl][comp].min() > 90:
                continue
            # Drop stray near-key JPEG islands.
            if float(np.mean(excess[sl][comp])) > 20.0:
                continue
            keep_ids.append(i)
        fg_mask = np.isin(flab, keep_ids)
    else:
        fg_mask = flab == largest

    if fill_holes:
        fg_mask = ndimage.binary_fill_holes(fg_mask)

    # Smooth alpha on the 2-pixel outer boundary band from key excess (preserves thin outlines!).
    dist_from_bg = ndimage.distance_transform_edt(fg_mask)
    edge_band = fg_mask & (dist_from_bg <= 2.2)
    edge_alpha = np.clip((48.0 - excess) / 42.0, 0.0, 1.0)
    alpha = np.where(fg_mask, 1.0, 0.0).astype(np.float32)
    alpha = np.where(edge_band, np.minimum(alpha, edge_alpha), alpha)

    clean_interior = fg_mask & (dist_from_bg > 1.5) & (excess < 12.0)
    if not np.any(clean_interior):
        clean_interior = fg_mask & (excess < 20.0)
    _, indices = ndimage.distance_transform_edt(~clean_interior, return_indices=True)

    out_rgb = arr.copy()
    fringe_zone = (~clean_interior) & ((alpha < 0.99) | (excess > 12.0))
    out_rgb[fringe_zone] = arr[indices[0][fringe_zone], indices[1][fringe_zone]]

    # Despill outer edge band (or full foreground when requested for translucent VFX).
    new_excess, _, _ = key_metrics(out_rgb, key)
    despill_zone = (alpha > 0.0) if despill_interior else ((dist_from_bg <= 2.5) & (alpha > 0.0))
    out_rgb = despill_rgb(out_rgb, new_excess, key, despill_zone)

    alpha_u8 = np.clip(np.round(alpha * 255.0), 0, 255).astype(np.uint8)
    rgb_u8 = np.clip(np.round(out_rgb), 0, 255).astype(np.uint8)
    rgb_u8[alpha_u8 == 0] = 0
    return Image.fromarray(np.dstack([rgb_u8, alpha_u8]), "RGBA")


def idle_metrics(pack_dir: Path) -> tuple[float, float]:
    idle_path = pack_dir / "idle.webp"
    heights = []
    bottoms = []
    with Image.open(idle_path) as im:
        for fr in ImageSequence.Iterator(im):
            a = np.asarray(fr.convert("RGBA"))[..., 3]
            ys, _ = np.nonzero(a > 16)
            if len(ys):
                heights.append(int(ys.max() - ys.min() + 1))
                bottoms.append(int(ys.max()))
    return float(np.median(heights)), float(np.median(bottoms)) + 1.0


def save_qa_strip(idle_f0: Image.Image, frames: list[Image.Image], dest: Path) -> None:
    cell = 190
    all_fr = [idle_f0] + frames
    w = cell * len(all_fr)
    canvas = Image.new("RGBA", (w, cell * 2), (42, 46, 58, 255))
    canvas.alpha_composite(Image.new("RGBA", (w, cell), (232, 232, 232, 255)), (0, cell))
    for i, fr in enumerate(all_fr):
        t = fr.copy()
        t.thumbnail((cell - 10, cell - 10), Image.LANCZOS)
        x = i * cell + (cell - t.width) // 2
        y = cell - 6 - t.height
        canvas.alpha_composite(t, (x, y))
        canvas.alpha_composite(t, (x, cell + y))
    dest.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(dest)


def main() -> None:
    parser = argparse.ArgumentParser(description="Convert 2x2 chroma-keyed sheet to lossless DeskDancer WebP.")
    parser.add_argument("slug", help="Character folder name under characters/<slug>/")
    parser.add_argument("clip_id", help="Target clip key & filename stem (e.g. dance_swift)")
    parser.add_argument("sheet", type=Path, help="Path to 2x2 sprite sheet image")
    parser.add_argument("--key", choices=("green", "magenta", "blue"), required=True)
    parser.add_argument("--cells", default="0,1,2,3", help="Comma-separated quadrant indices (0=TL,1=TR,2=BL,3=BR)")
    parser.add_argument("--mode", choices=("grounded", "single"), default="grounded")
    parser.add_argument("--durations", default="140,140,140,140", help="Comma-separated ms per frame")
    parser.add_argument("--loop", type=int, choices=(0, 1), default=0, help="0=infinite loop, 1=one-shot")
    parser.add_argument("--name", help="Display name in character.json (preserves existing if omitted)")
    parser.add_argument("--sound", help="Optional WAV filename in sounds/")
    parser.add_argument("--no-vfx", action="store_true", help="Keep only the single largest component")
    parser.add_argument("--despill-interior", action="store_true", help="Also despill chroma-key bleed inside translucent foreground VFX (e.g. bubbles)")
    parser.add_argument("--no-fill-holes", action="store_true", help="Do not fill enclosed chroma-key holes inside foreground (useful for translucent bubbles/rings)")
    parser.add_argument("--update-json", action="store_true", default=True, help="Update characters/<slug>/character.json")
    parser.add_argument("--qa-strip", type=Path, help="Optional path for side-by-side dark/light QA strip")
    args = parser.parse_args()

    pack_dir = REPO_ROOT / "characters" / args.slug
    if not pack_dir.exists():
        raise SystemExit(f"Missing pack dir: {pack_dir}")

    keep_indices = [int(x.strip()) for x in args.cells.split(",") if x.strip()]
    durations = [int(x.strip()) for x in args.durations.split(",") if x.strip()]
    if len(durations) == 1:
        durations = durations * len(keep_indices)
    if len(durations) != len(keep_indices):
        raise SystemExit(f"durations count ({len(durations)}) != cells count ({len(keep_indices)})")

    sheet = Image.open(args.sheet).convert("RGB")
    sw, sh = sheet.size
    cw, ch = sw // 2, sh // 2
    grid_coords = [(0, 0), (0, 1), (1, 0), (1, 1)]
    extracted = []
    bboxes = []
    for ci in keep_indices:
        r, c = grid_coords[ci]
        cell = sheet.crop((c * cw, r * ch, (c + 1) * cw, (r + 1) * ch))
        rgba = key_cell(np.asarray(cell), args.key, keep_vfx=not args.no_vfx, despill_interior=args.despill_interior, fill_holes=not args.no_fill_holes)
        bbox = rgba.getchannel("A").point(lambda v: 255 if v > 16 else 0).getbbox()
        if bbox is None:
            raise RuntimeError(f"{args.sheet.name} cell {ci} is empty")
        extracted.append(rgba)
        bboxes.append(bbox)

    target_h, ground_y = idle_metrics(pack_dir)
    if args.mode == "single":
        ref_hs = [bboxes[0][3] - bboxes[0][1]]
        if len(bboxes) >= 2:
            ref_hs.append(bboxes[-1][3] - bboxes[-1][1])
        ref_h = float(np.median(ref_hs))
        scale = target_h / max(1.0, ref_h)
        # Ensure tallest span / lowest-to-highest delta fits inside canvas margins.
        max_w = max(b[2] - b[0] for b in bboxes)
        min_top = min(b[1] for b in bboxes)
        ref_bot = float(np.median([bboxes[0][3], bboxes[-1][3]]))
        span_y = ref_bot - min_top
        max_scale_fit = min(MAX_CONTENT_SPAN / max(1.0, max_w), (ground_y - 10.0) / max(1.0, span_y))
        scale = min(scale, max_scale_fit)
        # Common horizontal center & baseline offset across the clip.
        ref_cx = float(np.median([(b[0] + b[2]) * 0.5 for b in bboxes]))
        out_frames = []
        for fr, b in zip(extracted, bboxes):
            nw = max(1, int(round(fr.width * scale)))
            nh = max(1, int(round(fr.height * scale)))
            rs = fr.resize((nw, nh), Image.LANCZOS)
            dx = int(round(256.0 - ref_cx * scale))
            dy = int(round((ground_y - 1.0) - ref_bot * scale))
            canvas = Image.new("RGBA", (CANVAS_SIZE, CANVAS_SIZE), (0, 0, 0, 0))
            canvas.alpha_composite(rs, (dx, dy))
            out_frames.append(canvas)
    else:
        med_h = float(np.median([b[3] - b[1] for b in bboxes]))
        max_w = max(b[2] - b[0] for b in bboxes)
        max_h = max(b[3] - b[1] for b in bboxes)
        scale = min(target_h / max(1.0, med_h), MAX_CONTENT_SPAN / max(1.0, max_w), (ground_y - 10.0) / max(1.0, max_h))
        out_frames = []
        for fr, b in zip(extracted, bboxes):
            pad = 4
            x0, y0 = max(0, b[0] - pad), max(0, b[1] - pad)
            x1, y1 = min(fr.width, b[2] + pad), min(fr.height, b[3] + pad)
            crop = fr.crop((x0, y0, x1, y1))
            nw = max(1, int(round(crop.width * scale)))
            nh = max(1, int(round(crop.height * scale)))
            rs = crop.resize((nw, nh), Image.LANCZOS)
            bx = (b[0] - x0) * scale
            by = (b[1] - y0) * scale
            bw = (b[2] - b[0]) * scale
            bh = (b[3] - b[1]) * scale
            dx = int(round(256.0 - bw * 0.5 - bx))
            dy = int(round((ground_y - 1.0) - bh - by))
            # Clamp strictly inside 6..505 so nothing ever touches canvas edge.
            dx = max(6 - int(round(bx)), min(CANVAS_SIZE - 6 - int(round(bx + bw)), dx))
            dy = max(6 - int(round(by)), min(CANVAS_SIZE - 6 - int(round(by + bh)), dy))
            canvas = Image.new("RGBA", (CANVAS_SIZE, CANVAS_SIZE), (0, 0, 0, 0))
            canvas.alpha_composite(rs, (dx, dy))
            out_frames.append(canvas)

    fringe = 0
    centers_x = []
    bottoms = []
    for canvas in out_frames:
        a = np.asarray(canvas)
        al = a[..., 3]
        ys, xs = np.nonzero(al > 16)
        if len(xs) == 0:
            raise RuntimeError("Empty output frame")
        centers_x.append(float((xs.min() + xs.max()) * 0.5))
        bottoms.append(int(ys.max()))
        ex, _, _ = key_metrics(a[..., :3].astype(np.float32), args.key)
        fringe += int(((al > 128) & (ex > 45.0)).sum())

    dst = pack_dir / f"{args.clip_id}.webp"
    out_frames[0].save(
        dst,
        format="WEBP",
        save_all=True,
        append_images=out_frames[1:],
        duration=durations,
        loop=args.loop,
        lossless=True,
        method=6,
    )
    anmf = dst.read_bytes().count(b"ANMF")
    anchor = [round(float(np.median(centers_x)), 1), round(float(np.median(bottoms)) + 1.0, 1)]
    print(f"OK {args.slug}/{args.clip_id}.webp: {dst.stat().st_size // 1024} KB, ANMF={anmf}, k={scale:.3f}, fringe={fringe}, anchor={anchor}, key={args.key}")

    if args.update_json:
        cj_path = pack_dir / "character.json"
        cj = json.loads(cj_path.read_text(encoding="utf-8"))
        existing = cj["clips"].get(args.clip_id, {})
        entry = dict(existing)
        entry["file"] = f"{args.clip_id}.webp"
        entry["anchor"] = anchor
        entry["loop"] = args.loop == 0
        if args.name:
            entry["name"] = args.name
        if args.sound:
            entry["sound"] = args.sound
        cj["clips"][args.clip_id] = entry
        with cj_path.open("w", encoding="utf-8", newline="\n") as f:
            f.write(json.dumps(cj, indent=2) + "\n")

    if args.qa_strip:
        with Image.open(pack_dir / "idle.webp") as im:
            idle_f0 = next(ImageSequence.Iterator(im)).convert("RGBA")
        save_qa_strip(idle_f0, out_frames, args.qa_strip)


if __name__ == "__main__":
    main()
