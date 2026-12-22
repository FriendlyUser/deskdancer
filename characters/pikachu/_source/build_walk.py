#!/usr/bin/env python3
"""Builds high-resolution characters/pikachu/walk.webp from one or more 2x2 chroma-green
(#00FF00) sprite sheets without upscaling or eroding thin warm-brown outlines.

Usage:
    python3 characters/pikachu/_source/build_walk.py <sheet_a> [sheet_b ...]
"""
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageSequence
from scipy import ndimage

REPO_ROOT = Path(__file__).resolve().parent.parent.parent.parent
PACK_DIR = REPO_ROOT / "characters" / "pikachu"
CANVAS_SIZE = 512
TARGET_GROUND_Y = 471.0
CENTER_X = 256.0
# 10 fps (100 ms) gives a crisp, bouncy 6-frame stride cycle with zero duplicate frames.
FRAME_DURATION_MS = 100


def outline_preserving_key(cell_rgb: np.ndarray) -> Image.Image:
    """Keys #00FF00 using border flood-fill + soft green-excess alpha + nearest-interior
    color decontamination, preserving delicate thin warm-brown outlines with zero erosion."""
    arr = cell_rgb.astype(np.float32)
    r, g, b = arr[..., 0], arr[..., 1], arr[..., 2]
    max_rb = np.maximum(r, b)
    green_excess = g - max_rb

    # Background seed: clear chroma-green regions.
    is_green = (g > 110.0) & (green_excess > 40.0)
    lab, _ = ndimage.label(is_green)
    border = set(np.unique(np.concatenate([lab[0, :], lab[-1, :], lab[:, 0], lab[:, -1]]))) - {0}
    bg_region = np.isin(lab, list(border))
    # Also strip enclosed green pockets (between tail/arm/legs), even if JPEG-darkened.
    strong_green = (g > 95.0) & (green_excess > 42.0)
    bg_mask = bg_region | strong_green

    # Main solid character mask (keeps warm-brown outlines intact — NO erosion!).
    raw_fg = ~bg_mask
    flab, fn = ndimage.label(raw_fg)
    if fn == 0:
        raise RuntimeError("Empty cell after chroma keying")
    sizes = ndimage.sum(raw_fg, flab, range(1, fn + 1))
    largest = int(np.argmax(sizes)) + 1
    fg_mask = flab == largest
    fg_mask = ndimage.binary_fill_holes(fg_mask)

    # Smooth alpha on the 2-pixel outer boundary band from green excess (preserves thin lines).
    dist_from_bg = ndimage.distance_transform_edt(fg_mask)
    edge_band = fg_mask & (dist_from_bg <= 2.2)
    # Fully opaque when green_excess <= 6, smoothly transparent as green_excess approaches 48.
    edge_alpha = np.clip((48.0 - green_excess) / 42.0, 0.0, 1.0)
    alpha = np.where(fg_mask, 1.0, 0.0).astype(np.float32)
    alpha = np.where(edge_band, np.minimum(alpha, edge_alpha), alpha)

    # Reference strictly interior non-green pixels for fringe decontamination (preserves dark-brown outline color!).
    clean_interior = fg_mask & (dist_from_bg > 1.5) & (green_excess < 12.0)
    if not np.any(clean_interior):
        clean_interior = fg_mask & (green_excess < 18.0)
    _, indices = ndimage.distance_transform_edt(~clean_interior, return_indices=True)

    out_rgb = arr.copy()
    # Replace RGB in outer boundary & transparent pixels with nearest clean interior pixel so 0% green halo remains.
    fringe_zone = (~clean_interior) & ((alpha < 0.99) | (green_excess > 12.0))
    out_rgb[fringe_zone] = arr[indices[0][fringe_zone], indices[1][fringe_zone]]

    # Final safety clamp against any subtle residual green spill on Pikachu (zero green in character art).
    or_, og, ob = out_rgb[..., 0], out_rgb[..., 1], out_rgb[..., 2]
    omax_rb = np.maximum(or_, ob)
    out_rgb[..., 1] = np.where((og > omax_rb) & (alpha > 0.0), omax_rb, og)

    # Zero RGB for fully transparent pixels to keep lossless WebP compact.
    alpha_u8 = np.clip(np.round(alpha * 255.0), 0, 255).astype(np.uint8)
    rgb_u8 = np.clip(np.round(out_rgb), 0, 255).astype(np.uint8)
    rgb_u8[alpha_u8 == 0] = 0
    return Image.fromarray(np.dstack([rgb_u8, alpha_u8]), "RGBA")


def idle_standing_height() -> float:
    idle_path = PACK_DIR / "idle.webp"
    with Image.open(idle_path) as im:
        heights = []
        for fr in ImageSequence.Iterator(im):
            a = np.asarray(fr.convert("RGBA"))[..., 3]
            ys, _ = np.nonzero(a > 16)
            if len(ys):
                heights.append(int(ys.max() - ys.min() + 1))
    return float(np.median(heights))


def extract_2x2_cells(sheet_path: Path, keep: set[int] | None = None) -> list[tuple[str, Image.Image, tuple[int, int, int, int]]]:
    sheet = Image.open(sheet_path).convert("RGB")
    sw, sh = sheet.size
    print(f"Loaded sheet: {sheet_path.name} ({sw}x{sh})")
    cw, ch = sw // 2, sh // 2
    items = []
    idx = 0
    for r in range(2):
        for c in range(2):
            if keep is not None and idx not in keep:
                idx += 1
                continue
            cell = sheet.crop((c * cw, r * ch, (c + 1) * cw, (r + 1) * ch))
            rgba = outline_preserving_key(np.asarray(cell))
            bbox = rgba.getchannel("A").point(lambda v: 255 if v > 16 else 0).getbbox()
            if bbox is None:
                raise RuntimeError(f"{sheet_path.name} cell ({r},{c}) is empty")
            items.append((f"{sheet_path.stem}:({r},{c})", rgba, bbox))
            print(f"  cell ({r},{c}) bbox={bbox} w={bbox[2]-bbox[0]} h={bbox[3]-bbox[1]}")
            idx += 1
    return items


def save_qa_comparison(idle_f0: Image.Image, walk_frames: list[Image.Image], dest: Path) -> None:
    """Places idle frame 0 right next to all walk frames on both dark grey and light grey."""
    cell = 200
    all_frames = [idle_f0] + walk_frames
    w = cell * len(all_frames)
    h = cell * 2
    canvas = Image.new("RGBA", (w, h), (42, 46, 58, 255))
    light = Image.new("RGBA", (w, cell), (232, 232, 232, 255))
    canvas.alpha_composite(light, (0, cell))
    for i, fr in enumerate(all_frames):
        t = fr.copy()
        t.thumbnail((cell - 12, cell - 12), Image.LANCZOS)
        x = i * cell + (cell - t.width) // 2
        y_top = cell - 6 - t.height
        canvas.alpha_composite(t, (x, y_top))
        canvas.alpha_composite(t, (x, cell + y_top))
    dest.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(dest)


def main() -> None:
    if len(sys.argv) < 2:
        raise SystemExit("Usage: build_walk.py <sheet_a> [sheet_b ...]")
    all_cells = []
    for arg in sys.argv[1:]:
        # Optional "@0,1" suffix selects specific quadrant indices (0=TL, 1=TR, 2=BL, 3=BR).
        if "@" in arg:
            path_str, sel = arg.rsplit("@", 1)
            keep = {int(x) for x in sel.split(",") if x.strip()}
        else:
            path_str, keep = arg, None
        all_cells.extend(extract_2x2_cells(Path(path_str).resolve(), keep))

    target_h = idle_standing_height()
    med_h = float(np.median([b[3] - b[1] for _, _, b in all_cells]))
    scale = target_h / med_h
    print(f"Scale: target_h={target_h:.1f}, med_h={med_h:.1f}, k={scale:.4f} (downscale={scale <= 1.0})")
    if scale > 1.05:
        raise RuntimeError(f"Refusing to upscale sprite cells (k={scale:.4f} > 1.05)")

    out_frames: list[Image.Image] = []
    centers_x: list[float] = []
    bottoms: list[int] = []
    green_fringe = 0
    magenta_px = 0
    for idx, (label, fr, b) in enumerate(all_cells):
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

        dx = int(round(CENTER_X - bw * 0.5 - bx))
        dy = int(round((TARGET_GROUND_Y - 1.0) - bh - by))
        canvas = Image.new("RGBA", (CANVAS_SIZE, CANVAS_SIZE), (0, 0, 0, 0))
        canvas.alpha_composite(rs, (dx, dy))

        arr = np.asarray(canvas)
        a = arr[..., 3]
        ys, xs = np.nonzero(a > 16)
        if xs.min() == 0 or ys.min() == 0 or xs.max() == CANVAS_SIZE - 1 or ys.max() == CANVAS_SIZE - 1:
            raise RuntimeError(f"Frame {idx} ({label}) touches canvas edge: x={xs.min()}..{xs.max()} y={ys.min()}..{ys.max()}")
        solid = a > 128
        gf = solid & ((arr[..., 1].astype(np.int32) - np.maximum(arr[..., 0], arr[..., 2]).astype(np.int32)) > 35)
        mf = solid & (arr[..., 0] > 220) & (arr[..., 1] < 40) & (arr[..., 2] > 220)
        green_fringe += int(gf.sum())
        magenta_px += int(mf.sum())
        centers_x.append(float((xs.min() + xs.max()) * 0.5))
        bottoms.append(int(ys.max()))
        out_frames.append(canvas)
        print(f"  out f{idx} ({label}): box=({xs.min()}..{xs.max()}, {ys.min()}..{ys.max()}) w={xs.max()-xs.min()+1} h={ys.max()-ys.min()+1}")

    out_path = PACK_DIR / "walk.webp"
    out_frames[0].save(
        out_path,
        format="WEBP",
        save_all=True,
        append_images=out_frames[1:],
        duration=[FRAME_DURATION_MS] * len(out_frames),
        loop=0,
        lossless=True,
        method=6,
    )
    anmf = out_path.read_bytes().count(b"ANMF")
    anchor = [round(float(np.median(centers_x)), 1), round(float(np.median(bottoms)) + 1.0, 1)]
    print(f"Saved {out_path} ({out_path.stat().st_size // 1024} KB), ANMF={anmf}, green_fringe={green_fringe}, magenta={magenta_px}, anchor={anchor}")

    cj_path = PACK_DIR / "character.json"
    cj = json.loads(cj_path.read_text(encoding="utf-8"))
    cj["clips"]["walk"]["anchor"] = anchor
    cj_path.write_text(json.dumps(cj, indent=2) + "\n", encoding="utf-8")
    print(f"Updated {cj_path} walk anchor -> {anchor}")

    # Save side-by-side QA strip (idle f0 next to all walk frames on dark and light grey).
    qa_out = Path(r"C:\Users\david\.gemini\antigravity\brain\3e870467-2206-400d-8718-f7aca95c40aa\scratch\pikachu_walk\pikachu_idle_vs_walk_qa.png")
    with Image.open(PACK_DIR / "idle.webp") as im:
        idle_f0 = next(ImageSequence.Iterator(im)).convert("RGBA")
    save_qa_comparison(idle_f0, out_frames, qa_out)
    print(f"Saved QA comparison: {qa_out}")


if __name__ == "__main__":
    main()
