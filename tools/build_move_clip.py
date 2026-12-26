#!/usr/bin/env python3
"""Converts a 2x2 chroma-keyed sprite sheet into a lossless animated WebP clip for DeskDancer.

Uses outline-preserving soft key-excess alpha keying (no harsh binary erosion), enclosed
key-pocket removal, optional preservation of nearby non-key VFX pieces (stars, bubbles,
leaves, petals, flames, sparks, dust), nearest-interior color decontamination, and
idle-height normalization matched to characters/<slug>/idle.webp.

Examples:
    python3 tools/build_move_clip.py snorlax action_body_slam sheet.jpg --key green --mode single --durations 200,180,320,240 --loop 1 --name "Body Slam"
    python3 tools/build_move_clip.py bulbasaur dance_vine_whip sheet.jpg --key magenta --durations 175,175,175,175 --loop 0 --name "Vine Whip Groove"
    python3 tools/build_move_clip.py bulbasaur dance_petal_breeze sheet.jpg --key blue --durations 175,175,175,175 --loop 0 --name "Petal Breeze Shimmy"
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
        balanced = np.abs(r - b) < 75.0
        is_key = (r > 120.0) & (b > 120.0) & (excess > 40.0) & balanced
        strong = (r > 165.0) & (b > 165.0) & (g < 90.0) & (excess > 95.0) & balanced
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
    fringe_zone = (~clean_interior) & (dist_from_bg <= 3.0) & ((alpha < 0.99) | (excess > 12.0))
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


def _kmeans_rgb(pixels: np.ndarray, k: int = 5, iters: int = 20) -> tuple[np.ndarray, np.ndarray]:
    """Deterministic RGB k-means initialized at evenly spaced luminance percentiles."""
    luma = 0.299 * pixels[:, 0] + 0.587 * pixels[:, 1] + 0.114 * pixels[:, 2]
    order = np.argsort(luma)
    init_idx = order[(np.linspace(0.05, 0.95, k) * (len(order) - 1)).astype(int)]
    centers = pixels[init_idx].astype(np.float32)
    labels = np.zeros(len(pixels), dtype=np.int32)
    for _ in range(iters):
        dists = np.linalg.norm(pixels[:, None, :] - centers[None, :, :], axis=2)
        new_labels = np.argmin(dists, axis=1).astype(np.int32)
        if np.array_equal(new_labels, labels):
            break
        labels = new_labels
        for c in range(k):
            mask = labels == c
            if np.any(mask):
                centers[c] = pixels[mask].mean(axis=0)
    return centers, labels


def _piecewise_channel(x: np.ndarray, sq: np.ndarray, tq: np.ndarray) -> np.ndarray:
    """Monotone piecewise-linear quantile transfer per channel with tiny-span fallback."""
    out = np.empty_like(x, dtype=np.float32)
    for ch in range(3):
        s10, s50, s90 = float(sq[0, ch]), float(sq[1, ch]), float(sq[2, ch])
        t10, t50, t90 = float(tq[0, ch]), float(tq[1, ch]), float(tq[2, ch])
        if s90 - s10 < 6.0:
            out[..., ch] = x[..., ch] + (t50 - s50)
        else:
            s10 = min(s10, s50 - 1.0)
            s90 = max(s90, s50 + 1.0)
            s10 = max(1.0, s10)
            s90 = min(254.0, s90)
            s50 = float(np.clip(s50, s10 + 1.0, s90 - 1.0))
            xp = np.array([0.0, s10, s50, s90, 255.0], dtype=np.float32)
            fp = np.array([0.0, t10, t50, t90, 255.0], dtype=np.float32)
            out[..., ch] = np.interp(x[..., ch], xp, fp)
    return out


def match_idle_palette(frames: list[Image.Image], pack_dir: Path) -> list[Image.Image]:
    """Transfers body tonal quantiles from idle.webp while leaving non-body VFX untouched."""
    idle_path = pack_dir / "idle.webp"
    idle_chunks = []
    with Image.open(idle_path) as im:
        for fr in ImageSequence.Iterator(im):
            arr = np.asarray(fr.convert("RGBA"))
            idle_chunks.append(arr[..., :3][arr[..., 3] > 200])
    idle_px = np.concatenate(idle_chunks, axis=0).astype(np.float32)
    if len(idle_px) == 0:
        return frames
    if len(idle_px) > 40000:
        step = max(1, len(idle_px) // 40000)
        idle_px = idle_px[::step][:40000]

    centers, labels = _kmeans_rgb(idle_px, k=5, iters=20)
    keep = []
    tgt_q = []
    for c in range(len(centers)):
        mask = labels == c
        if mask.sum() >= max(1, int(0.01 * len(idle_px))):
            keep.append(centers[c])
            tgt_q.append(np.percentile(idle_px[mask], [10, 50, 90], axis=0).astype(np.float32))
    if not keep:
        return frames
    mu = np.stack(keep, axis=0)  # (C, 3)

    clip_chunks = []
    for fr in frames:
        arr = np.asarray(fr)
        clip_chunks.append(arr[..., :3][arr[..., 3] > 200])
    clip_px = np.concatenate(clip_chunks, axis=0).astype(np.float32)
    if len(clip_px) == 0:
        return frames
    clip_sample = clip_px[:: max(1, len(clip_px) // 60000)]
    dists_s = np.linalg.norm(clip_sample[:, None, :] - mu[None, :, :], axis=2)
    idx_s = np.argmin(dists_s, axis=1)
    dmin_s = dists_s[np.arange(len(clip_sample)), idx_s]
    is_body_s = dmin_s < 62.0

    src_q = []
    for c in range(len(mu)):
        m = is_body_s & (idx_s == c)
        if int(m.sum()) >= 200:
            src_q.append(np.percentile(clip_sample[m], [10, 50, 90], axis=0).astype(np.float32))
        else:
            src_q.append(tgt_q[c].copy())

    matched = []
    for fr in frames:
        arr = np.asarray(fr).copy()
        rgb = arr[..., :3].astype(np.float32)
        alpha = arr[..., 3]
        fg = alpha > 0
        if np.any(fg):
            px = rgb[fg]
            d = np.linalg.norm(px[:, None, :] - mu[None, :, :], axis=2)
            dmin = d.min(axis=1)
            w_body = np.clip((68.0 - dmin) / 22.0, 0.0, 1.0)[:, None]
            # Soft Gaussian weights across discovered idle tonal clusters.
            log_w = -0.5 * (d / 32.0) ** 2
            log_w -= log_w.max(axis=1, keepdims=True)
            wc = np.exp(log_w)
            wc /= np.maximum(1e-8, wc.sum(axis=1, keepdims=True))
            mapped = np.zeros_like(px, dtype=np.float32)
            for c in range(len(mu)):
                mc = _piecewise_channel(px, src_q[c], tgt_q[c])
                mapped += wc[:, c : c + 1] * mc
            blended = px * (1.0 - w_body) + mapped * w_body
            rgb[fg] = np.clip(np.round(blended), 0.0, 255.0)
        rgb[~fg] = 0.0
        arr[..., :3] = rgb.astype(np.uint8)
        matched.append(Image.fromarray(arr, "RGBA"))
    return matched


def _order_clips(clips: dict) -> dict:
    """Orders clip entries deterministically: core states, dances, actions, then others."""
    core_order = ("idle", "walk", "sit", "sleep", "drag", "fall")
    ordered: dict = {}
    for k in core_order:
        if k in clips:
            ordered[k] = clips[k]
    if "dance" in clips:
        ordered["dance"] = clips["dance"]
    for k, v in clips.items():
        if k not in ordered and k.startswith("dance"):
            ordered[k] = v
    for k, v in clips.items():
        if k not in ordered and k.startswith("action_"):
            ordered[k] = v
    for k, v in clips.items():
        if k not in ordered:
            ordered[k] = v
    return ordered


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
    parser = argparse.ArgumentParser(description="Convert one or more 2x2 chroma-keyed sheets to lossless DeskDancer WebP.")
    parser.add_argument("slug", help="Character folder name under characters/<slug>/")
    parser.add_argument("clip_id", help="Target clip key & filename stem (e.g. dance_swift)")
    parser.add_argument("sheets", nargs="+", type=Path, help="One or more 2x2 sprite sheet images")
    parser.add_argument("--key", choices=("green", "magenta", "blue"), required=True)
    parser.add_argument("--cells", default="0,1,2,3", help="Comma-separated quadrant indices per sheet (0=TL,1=TR,2=BL,3=BR)")
    parser.add_argument("--mode", choices=("grounded", "single"), default="grounded")
    parser.add_argument("--durations", default="175", help="Comma-separated ms per frame (single value broadcasts to all frames)")
    parser.add_argument("--loop", type=int, choices=(0, 1), default=0, help="0=infinite loop, 1=one-shot")
    parser.add_argument("--name", help="Display name in character.json (preserves existing if omitted)")
    parser.add_argument("--sound", help="Optional WAV filename in sounds/")
    parser.add_argument("--trigger-frame", type=int, help="Optional interaction triggerFrame to update in character.json")
    parser.add_argument("--airborne-frames", default="", help="Comma-separated 0-based frame indices lifted in --mode single")
    parser.add_argument("--airborne-lift-px", type=float, default=36.0, help="Peak parabolic vertical lift in px for --airborne-frames")
    parser.add_argument("--max-scale", type=float, help="Optional hard cap on resize scale factor")
    parser.add_argument("--no-vfx", action="store_true", help="Keep only the single largest component")
    parser.add_argument("--despill-interior", action="store_true", help="Also despill chroma-key bleed inside translucent foreground VFX (e.g. bubbles)")
    parser.add_argument("--no-fill-holes", action="store_true", help="Do not fill enclosed chroma-key holes inside foreground (useful for translucent bubbles/rings)")
    parser.add_argument("--match-idle-palette", action="store_true", help="Transfer foreground body palette and shading quantiles from characters/<slug>/idle.webp while leaving non-body VFX untouched")
    parser.add_argument("--update-json", action="store_true", default=True, help="Update characters/<slug>/character.json")
    parser.add_argument("--qa-strip", type=Path, help="Optional path for side-by-side dark/light QA strip")
    args = parser.parse_args()

    pack_dir = REPO_ROOT / "characters" / args.slug
    if not pack_dir.exists():
        raise SystemExit(f"Missing pack dir: {pack_dir}")

    keep_indices = [int(x.strip()) for x in args.cells.split(",") if x.strip()]
    airborne = {int(x.strip()) for x in args.airborne_frames.split(",") if x.strip()}
    grid_coords = [(0, 0), (0, 1), (1, 0), (1, 1)]
    extracted = []
    bboxes = []
    for sheet_path in args.sheets:
        sheet = Image.open(sheet_path).convert("RGB")
        sw, sh = sheet.size
        cw, ch = sw // 2, sh // 2
        for ci in keep_indices:
            r, c = grid_coords[ci]
            cell = sheet.crop((c * cw, r * ch, (c + 1) * cw, (r + 1) * ch))
            rgba = key_cell(np.asarray(cell), args.key, keep_vfx=not args.no_vfx, despill_interior=args.despill_interior, fill_holes=not args.no_fill_holes)
            bbox = rgba.getchannel("A").point(lambda v: 255 if v > 16 else 0).getbbox()
            if bbox is None:
                raise RuntimeError(f"{sheet_path.name} cell {ci} is empty")
            extracted.append(rgba)
            bboxes.append(bbox)

    durations = [int(x.strip()) for x in args.durations.split(",") if x.strip()]
    if len(durations) == 1:
        durations = durations * len(extracted)
    if len(durations) != len(extracted):
        raise SystemExit(f"durations count ({len(durations)}) != frames count ({len(extracted)})")
    if args.trigger_frame is not None and not (0 <= args.trigger_frame < len(extracted)):
        raise SystemExit(f"trigger-frame {args.trigger_frame} out of range for {len(extracted)} frames")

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
        ref_bot = float(max(bboxes[0][3], bboxes[-1][3]))
        span_y = ref_bot - min_top
        max_scale_fit = min(MAX_CONTENT_SPAN / max(1.0, max_w), (ground_y - 10.0) / max(1.0, span_y))
        scale = min(scale, max_scale_fit)
        if args.max_scale is not None:
            scale = min(scale, args.max_scale)
        if scale > 1.10:
            print(f"WARN: upscaling by {scale:.3f}x (>1.10x)")
        # Common horizontal center & baseline offset across the clip.
        ref_cx = float(np.median([(b[0] + b[2]) * 0.5 for b in bboxes]))
        out_frames = []
        air_sorted = sorted(i for i in airborne if 0 <= i < len(extracted))
        air_n = len(air_sorted)
        for idx, (fr, b) in enumerate(zip(extracted, bboxes)):
            nw = max(1, int(round(fr.width * scale)))
            nh = max(1, int(round(fr.height * scale)))
            rs = fr.resize((nw, nh), Image.LANCZOS)
            dx = int(round(256.0 - ref_cx * scale))
            if airborne:
                if idx in air_sorted:
                    pos = air_sorted.index(idx)
                    t = (pos + 1.0) / (air_n + 1.0)
                    # Smooth parabolic arc peaking at 1.0 at mid-air.
                    lift = args.airborne_lift_px * (4.0 * t * (1.0 - t))
                    dy = int(round((ground_y - 1.0 - lift) - b[3] * scale))
                else:
                    dy = int(round((ground_y - 1.0) - b[3] * scale))
                dy = max(6 - int(round(b[1] * scale)), min(CANVAS_SIZE - 6 - int(round(b[3] * scale)), dy))
            else:
                dy = int(round((ground_y - 1.0) - ref_bot * scale))
            canvas = Image.new("RGBA", (CANVAS_SIZE, CANVAS_SIZE), (0, 0, 0, 0))
            canvas.alpha_composite(rs, (dx, dy))
            out_frames.append(canvas)
    else:
        med_h = float(np.median([b[3] - b[1] for b in bboxes]))
        max_w = max(b[2] - b[0] for b in bboxes)
        max_h = max(b[3] - b[1] for b in bboxes)
        scale = min(target_h / max(1.0, med_h), MAX_CONTENT_SPAN / max(1.0, max_w), (ground_y - 10.0) / max(1.0, max_h))
        if args.max_scale is not None:
            scale = min(scale, args.max_scale)
        if scale > 1.10:
            print(f"WARN: upscaling by {scale:.3f}x (>1.10x)")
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

    if args.match_idle_palette:
        out_frames = match_idle_palette(out_frames, pack_dir)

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
    anchor_y = (max(bottoms[0], bottoms[-1]) if args.mode == "single" and len(bottoms) >= 2 else float(np.median(bottoms))) + 1.0
    anchor = [round(float(np.median(centers_x)), 1), round(anchor_y, 1)]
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
        if args.trigger_frame is not None and isinstance(entry.get("interaction"), dict):
            entry["interaction"]["triggerFrame"] = args.trigger_frame
        cj["clips"][args.clip_id] = entry
        cj["clips"] = _order_clips(cj["clips"])
        with cj_path.open("w", encoding="utf-8", newline="\n") as f:
            f.write(json.dumps(cj, indent=2) + "\n")

    if args.qa_strip:
        with Image.open(pack_dir / "idle.webp") as im:
            idle_f0 = next(ImageSequence.Iterator(im)).convert("RGBA")
        save_qa_strip(idle_f0, out_frames, args.qa_strip)


if __name__ == "__main__":
    main()
