#!/usr/bin/env python3
"""Refine all 20 Spring Deerling animations for DeskDancer.

Fixes applied over the 2026-12-14 rebuild:
- Fixes sit.webp and sleep.webp being scaled ~1.19x too large (their lying-down
  height had been normalised to the standing height 370px instead of matching
  idle's head/torso anatomy ~305px, as seen in action_nod_off's lying frames).
- Stabilises per-frame jitter on sit (f0 -4% size, f8 -12px shift) and sleep
  (f0 -4% size) so both loops are silky smooth with zero seam snap.
- Removes flickering baked-in cyan Zzz letters from sleep.webp so they do not
  clash with DeskDancer's own floating Zzz sleep particles.
- Fixes action_nod_off lying-down frames (f3..f9, f11..f12) levitating ~18px
  above the floor while preserving the genuine startled hop on f10.
- Fixes dance_bounce being +7.6% oversized (395px -> 367px) and drops its
  duplicate end frame (f7 ~= f0) for a springy, seamless 7-frame bounce loop.
- Fixes dance_star_jump's abrupt upright-to-crouch seam pop (diff 118.6) by
  reordering the recovery into a monotonic crouch entry starting upright at f12
  so entering from idle and looping are both seamless.
- Removes green/blue chroma spill and decontaminates outer anti-aliased edges
  across all 20 clips (preserving green grass in action_graze_nibble, petals,
  sparkles, pollen, and butterfly wings), and cleans tiny stray noise specks.
- Updates character.json: adds display name "Take Down" for action_sig_take_down
  (fixing "Sig Take Down" in menus) and replaces action_run's linear travel with
  an eased curve synced to the gallop frames so hooves never slide while standing.
"""

import json
import os
import statistics
import struct
import sys
import numpy as np
from PIL import Image
from scipy import ndimage

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
PACK_DIR = os.path.dirname(SCRIPT_DIR)
SRC_DIR = sys.argv[1] if len(sys.argv) > 1 else PACK_DIR
OUT_DIR = sys.argv[2] if len(sys.argv) > 2 else PACK_DIR

TARGET_H = 367.0
GROUND = 490
CENTRE_X = 256
ANCHOR = [256, 492]


def load_rgba_frames(path):
    im = Image.open(path)
    frames = []
    for i in range(getattr(im, "n_frames", 1)):
        im.seek(i)
        frames.append(np.asarray(im.convert("RGBA")).copy())
    return frames


def main_comp_bbox(arr, thresh=128):
    m = arr[:, :, 3] > thresh
    if not m.any():
        return (0, 0, 1, 1)
    lab, nc = ndimage.label(m)
    sz = ndimage.sum(m, lab, range(1, nc + 1))
    lg = int(np.argmax(sz)) + 1
    s = ndimage.find_objects(lab)[lg - 1]
    return (s[1].start, s[0].start, s[1].stop, s[0].stop)


def keep_largest_only(arr):
    """Keep only the main character component (used to remove detached baked Zzz in sleep)."""
    out = arr.copy()
    m = out[:, :, 3] > 15
    lab, nc = ndimage.label(m)
    if nc <= 1:
        return out
    sz = ndimage.sum(m, lab, range(1, nc + 1))
    lg = int(np.argmax(sz)) + 1
    # Keep pixels within 3px of main component so soft AA edges stay intact
    keep = ndimage.binary_dilation(lab == lg, iterations=3)
    out[~keep] = 0
    return out


def drop_tiny_specks(arr, max_size=14, max_dist=None):
    out = arr.copy()
    m = out[:, :, 3] > 15
    lab, nc = ndimage.label(m)
    if nc <= 1:
        return out
    sz = ndimage.sum(m, lab, range(1, nc + 1))
    lg = int(np.argmax(sz)) + 1
    dist = ndimage.distance_transform_edt(lab != lg)
    objs = ndimage.find_objects(lab)
    for i in range(1, nc + 1):
        if i == lg:
            continue
        s = objs[i - 1]
        dmin = float(dist[s][lab[s] == i].min())
        if sz[i - 1] <= max_size or (max_dist is not None and dmin > max_dist):
            out[lab == i] = 0
    return out


def decontaminate_edges(arr, despill="green"):
    """Despill chroma fringe and clean faint outer AA edges without harming dark outlines."""
    out = arr.copy()
    r = out[:, :, 0].astype(np.float32)
    g = out[:, :, 1].astype(np.float32)
    b = out[:, :, 2].astype(np.float32)
    a = out[:, :, 3].astype(np.float32)

    if despill == "green":
        near_trans = ndimage.binary_dilation(a < 235, iterations=2)
        strong_green = (a > 0) & (g > r + 22) & (g > b + 18) & (g > 60)
        a[strong_green & (near_trans | (a < 235))] = 0
        max_rb = np.maximum(r, b)
        spill = np.maximum(0.0, g - max_rb)
        rim = ndimage.binary_dilation(a < 245, iterations=4)
        mask_sp = (a > 0) & ((rim & (spill > 0)) | (spill > 10))
        g[mask_sp] = max_rb[mask_sp]
        out[:, :, 1] = np.clip(np.round(g), 0, 255).astype(np.uint8)
    elif despill == "blue":
        # Preserve green grass; remove chroma-blue spill & pale blue fringe
        near_trans = ndimage.binary_dilation(a < 235, iterations=2)
        strong_blue = (a > 0) & (b > r + 30) & (b > g + 22) & (b > 75)
        a[strong_blue & (near_trans | (a < 235))] = 0
        max_rg = np.maximum(r, g)
        rim = ndimage.binary_dilation(a < 245, iterations=4)
        mask_sp = (a > 0) & rim & (b > max_rg)
        b[mask_sp] = max_rg[mask_sp]
        out[:, :, 2] = np.clip(np.round(b), 0, 255).astype(np.uint8)

    out[:, :, 3] = np.clip(np.round(a), 0, 255).astype(np.uint8)

    # Pull faint outer fringe (1 <= a < 160) from nearest outline/solid pixel (a >= 180)
    src_mask = out[:, :, 3] >= 180
    outer = (out[:, :, 3] >= 1) & (out[:, :, 3] < 160)
    if outer.any() and src_mask.any():
        dist, inds = ndimage.distance_transform_edt(~src_mask, return_indices=True)
        pull = outer & (dist <= 3.0)
        if pull.any():
            out[pull, 0] = out[inds[0, pull], inds[1, pull], 0]
            out[pull, 1] = out[inds[0, pull], inds[1, pull], 1]
            out[pull, 2] = out[inds[0, pull], inds[1, pull], 2]

    out[out[:, :, 3] == 0, :3] = 0
    return out


def shift_int(arr, dx, dy):
    H, W = arr.shape[:2]
    dst = np.zeros_like(arr)
    sx0 = max(0, -dx)
    sy0 = max(0, -dy)
    sx1 = min(W, W - dx)
    sy1 = min(H, H - dy)
    if sx1 > sx0 and sy1 > sy0:
        dst[sy0 + dy:sy1 + dy, sx0 + dx:sx1 + dx] = arr[sy0:sy1, sx0:sx1]
    return dst


def scale_frame(arr, k, target_cx=CENTRE_X, target_bot=GROUND, align_left_x=None, despill="green"):
    """Resize one frame by factor k and place on 512x512 canvas."""
    im = Image.fromarray(arr, "RGBA")
    bb = main_comp_bbox(arr)
    ab = im.getchannel("A").getbbox()
    if ab is None:
        return np.zeros((512, 512, 4), dtype=np.uint8)
    pad = 6
    x0 = max(0, ab[0] - pad)
    y0 = max(0, ab[1] - pad)
    x1 = min(im.width, ab[2] + pad)
    y1 = min(im.height, ab[3] + pad)
    crop = im.crop((x0, y0, x1, y1))
    nw = max(1, int(round(crop.width * k)))
    nh = max(1, int(round(crop.height * k)))
    rs = crop.resize((nw, nh), Image.LANCZOS)
    if align_left_x is not None:
        dx = int(round(align_left_x + (x0 - bb[0]) * k))
    else:
        cx = (bb[0] + bb[2]) / 2.0
        dx = int(round(target_cx + (x0 - cx) * k))
    dy = int(round(target_bot + (y0 - bb[3]) * k))
    cnv = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
    cnv.alpha_composite(rs, (dx, dy))
    return decontaminate_edges(np.asarray(cnv).copy(), despill=despill)


def transform_single(frames, scale, ref_indices, target_cx=CENTRE_X, target_bot=GROUND, despill="green"):
    bbs = [main_comp_bbox(f) for f in frames]
    ref = [bbs[i] for i in ref_indices]
    med_cx = statistics.median((b[0] + b[2]) / 2.0 for b in ref)
    med_bot = statistics.median(b[3] for b in ref)
    tx = target_cx - med_cx * scale
    ty = target_bot - med_bot * scale

    out = []
    for arr in frames:
        im = Image.fromarray(arr, "RGBA")
        ab = im.getchannel("A").getbbox()
        if ab is None:
            out.append(np.zeros((512, 512, 4), dtype=np.uint8))
            continue
        pad = 6
        x0 = max(0, ab[0] - pad)
        y0 = max(0, ab[1] - pad)
        x1 = min(im.width, ab[2] + pad)
        y1 = min(im.height, ab[3] + pad)
        crop = im.crop((x0, y0, x1, y1))
        nw = max(1, int(round(crop.width * scale)))
        nh = max(1, int(round(crop.height * scale)))
        rs = crop.resize((nw, nh), Image.LANCZOS)
        dx = int(round(x0 * scale + tx))
        dy = int(round(y0 * scale + ty))
        cnv = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
        cnv.alpha_composite(rs, (dx, dy))
        out.append(decontaminate_edges(np.asarray(cnv).copy(), despill=despill))
    return out


def save_webp(frames, durs, loop, path):
    imgs = [f if isinstance(f, Image.Image) else Image.fromarray(f, "RGBA") for f in frames]
    assert len(imgs) == len(durs), f"len mismatch {len(imgs)} != {len(durs)}"
    assert all(d >= 20 for d in durs), f"unsafe duration in {durs}"
    imgs[0].save(
        path,
        format="WEBP",
        save_all=True,
        append_images=imgs[1:],
        duration=durs,
        loop=loop,
        lossless=True,
        method=6,
    )
    data = open(path, "rb").read()
    got_durs = []
    got_loop = None
    i = 12
    while i < len(data) - 8:
        typ = data[i:i + 4]
        ln = struct.unpack("<I", data[i + 4:i + 8])[0]
        p = data[i + 8:i + 8 + ln]
        if typ == b"ANIM" and len(p) >= 6:
            got_loop = struct.unpack("<H", p[4:6])[0]
        elif typ == b"ANMF" and len(p) >= 16:
            got_durs.append(int.from_bytes(p[12:15], "little"))
        i += 8 + ln + (ln & 1)
    assert len(got_durs) == len(durs), f"{path}: ANMF count {len(got_durs)} != {len(durs)}"
    assert got_durs == durs, f"{path}: durations mismatch {got_durs} != {durs}"
    assert got_loop == loop, f"{path}: loop mismatch {got_loop} != {loop}"
    print(f"  saved {os.path.basename(path):28s}: {len(imgs):2d}f  {sum(durs):5d}ms  loop={got_loop}  {os.path.getsize(path)/1024:6.0f}KB")


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    print(f"Refining Deerling from {SRC_DIR} -> {OUT_DIR}")

    # 1. idle (16f, 2400ms): clean green edge spill
    frs = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "idle.webp"))]
    idle_durs = [161, 161, 161, 161, 104, 104, 104, 161, 161, 161, 161, 161, 161, 161, 161, 156]
    save_webp(frs, idle_durs, 0, os.path.join(OUT_DIR, "idle.webp"))

    # Helper: fine integer (dx, dy) registration of near-static frame against a reference frame
    def align_to_ref(arr, ref, max_shift=12):
        best_d, best_xy = 1e9, (0, 0)
        p_ref = ref[:, :, :3].astype(np.float32) * (ref[:, :, 3:4] / 255.0)
        p_arr = arr[:, :, :3].astype(np.float32) * (arr[:, :, 3:4] / 255.0)
        # Search coarse then fine
        for step, rad, base in [(2, max_shift, (0, 0)), (1, 2, None)]:
            bx, by = base if base is not None else best_xy
            for dy in range(by - rad, by + rad + 1, step):
                for dx in range(bx - rad, bx + rad + 1, step):
                    sh = shift_int(p_arr, dx, dy)
                    d = float(np.mean(np.abs(sh - p_ref)))
                    if d < best_d:
                        best_d = d
                        best_xy = (dx, dy)
        return shift_int(arr, best_xy[0], best_xy[1])

    # 2. sit (17f, 2520ms): FIX 1.19x bloated scale (367 -> ~307px matching action_nod_off[3] & idle)
    #    + fix f0 -4% size jitter with fine alignment to f15 + smooth glance at camera (f7->f9->f8->f9->f10..f15)!
    raw_sit = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "sit.webp"))]
    sit_base_k = 0.84
    sit_ref_w = statistics.median(main_comp_bbox(raw_sit[i])[2] - main_comp_bbox(raw_sit[i])[0] for i in [1, 3, 6, 7, 11, 12, 14, 15])
    sit_ref_left = CENTRE_X - (sit_ref_w * sit_base_k) / 2.0
    sit_scaled = []
    for idx, f in enumerate(raw_sit):
        bb = main_comp_bbox(f)
        if idx == 0:
            k = sit_base_k * (366.5 / (bb[3] - bb[1]))
            sit_scaled.append(scale_frame(f, k, align_left_x=sit_ref_left, target_bot=GROUND))
        else:
            sit_scaled.append(scale_frame(f, sit_base_k, align_left_x=sit_ref_left, target_bot=GROUND))
    # Fine-align f0 to f15 and f8 to f9 so torso stays rock-still on the floor
    sit_scaled[0] = align_to_ref(sit_scaled[0], sit_scaled[15], max_shift=10)
    sit_scaled[8] = align_to_ref(sit_scaled[8], sit_scaled[9], max_shift=12)
    # Smooth glance-in (f9 before f8) and warm hold on f8 looking at the user
    sit_out = (
        sit_scaled[0:8]
        + [sit_scaled[9], sit_scaled[8]]
        + sit_scaled[9:16]
    )
    sit_durs = [155, 155, 155, 155, 100, 100, 155, 155, 130, 260, 140, 150, 150, 150, 150, 150, 150]
    save_webp(sit_out, sit_durs, 0, os.path.join(OUT_DIR, "sit.webp"))

    # 3. sleep (16f, 2500ms): REMOVE flickering baked-in cyan Zzz letters + FIX 1.19x bloated scale
    #    + fix f0 -4% size jitter with fine alignment to f15 so loop seam is seamless!
    raw_sl = [decontaminate_edges(keep_largest_only(f)) for f in load_rgba_frames(os.path.join(SRC_DIR, "sleep.webp"))]
    sl_base_k = 0.83
    sl_ref_w = statistics.median(main_comp_bbox(raw_sl[i])[2] - main_comp_bbox(raw_sl[i])[0] for i in range(1, 16))
    sl_ref_left = CENTRE_X - (sl_ref_w * sl_base_k) / 2.0
    sl_out = []
    for idx, f in enumerate(raw_sl):
        bb = main_comp_bbox(f)
        k = sl_base_k * (368.0 / (bb[3] - bb[1])) if idx == 0 else sl_base_k
        sl_out.append(scale_frame(f, k, align_left_x=sl_ref_left, target_bot=GROUND))
    sl_out[0] = align_to_ref(sl_out[0], sl_out[15], max_shift=10)
    save_webp(sl_out, [156] * 15 + [160], 0, os.path.join(OUT_DIR, "sleep.webp"))

    # 4. walk (16f, 880ms): clean green edge spill + natural stride pace matching WalkSpeed=0.55
    frs = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "walk.webp"))]
    save_webp(frs, [55] * len(frs), 0, os.path.join(OUT_DIR, "walk.webp"))

    # 5. dance_happy (16f, 1440ms): clean edges & livelier rhythmic prance
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=12) for f in load_rgba_frames(os.path.join(SRC_DIR, "dance_happy.webp"))]
    save_webp(frs, [90] * len(frs), 0, os.path.join(OUT_DIR, "dance_happy.webp"))

    # 6. dance_spin (16f, 960ms): clean green edge spill + graceful 1-sec turnaround
    frs = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "dance_spin.webp"))]
    save_webp(frs, [60] * len(frs), 0, os.path.join(OUT_DIR, "dance_spin.webp"))

    # 7. dance_trot_happy (16f, 880ms): clean green edge spill
    frs = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "dance_trot_happy.webp"))]
    save_webp(frs, [55] * len(frs), 0, os.path.join(OUT_DIR, "dance_trot_happy.webp"))

    # 8. dance_bounce (8f -> 7f seamless loop): FIX +7.6% oversized bug (395 -> 367px)
    #    and drop duplicate f7 (near-clone of f0) for a springy bounce with hang-time at apex f4
    raw_b = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "dance_bounce.webp"))[:-1]]
    h0 = main_comp_bbox(raw_b[0])[3] - main_comp_bbox(raw_b[0])[1]
    b_out = transform_single(raw_b, scale=TARGET_H / h0, ref_indices=[0], target_cx=CENTRE_X, target_bot=GROUND)
    save_webp(b_out, [100, 110, 95, 95, 125, 95, 110], 0, os.path.join(OUT_DIR, "dance_bounce.webp"))

    # 9. action_sig_take_down (16f, 2016ms): clean green spill & tiny noise dots, punchy charge/impact timing
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=10) for f in load_rgba_frames(os.path.join(SRC_DIR, "action_sig_take_down.webp"))]
    td_durs = [120, 120, 125, 130, 135, 100, 100, 150, 130, 135, 130, 130, 130, 125, 125, 131]
    save_webp(frs, td_durs, 1, os.path.join(OUT_DIR, "action_sig_take_down.webp"))

    # 10. dance_zoomies (16f, 672ms): clean green edge spill & tiny 1-15px dots (keep dust puffs)
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=15) for f in load_rgba_frames(os.path.join(SRC_DIR, "dance_zoomies.webp"))]
    save_webp(frs, [42] * len(frs), 0, os.path.join(OUT_DIR, "dance_zoomies.webp"))

    # 11. dance_star_jump (16f, 1020ms): FIX upright-to-crouch seam pop!
    #     Start upright (f12 -> f14 -> f15 -> f13 -> f0 -> f1 crouch -> f2..f9 star leap -> f10..f11 land -> f12)
    raw_sj = [drop_tiny_specks(decontaminate_edges(f), max_size=12) for f in load_rgba_frames(os.path.join(SRC_DIR, "dance_star_jump.webp"))]
    sj_order = [12, 14, 15, 13, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]
    sj_out = [raw_sj[i] for i in sj_order]
    # Give peak sparkle leap slight hang-time & snappy crouch takeoff
    sj_durs = [60, 55, 55, 55, 60, 70, 60, 60, 65, 75, 80, 75, 65, 60, 65, 60]
    save_webp(sj_out, sj_durs, 0, os.path.join(OUT_DIR, "dance_star_jump.webp"))

    # 12. action_nod_off (16f, 2600ms): FIX 18px levitation on lying frames (f3..f9, f11..f12)
    #     while preserving genuine startled hop on f10!
    raw_nod = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "action_nod_off.webp"))]
    nod_out = []
    for idx, f in enumerate(raw_nod):
        bb = main_comp_bbox(f)
        if idx in (2, 3, 4, 5, 6, 7, 8, 9, 11, 12, 13, 14, 15):
            dy = GROUND - bb[3]
            nod_out.append(shift_int(f, 0, dy))
        elif idx == 10:
            # Startled hop: lifted 14px off the floor (bot=476 vs grounded 490)
            dy = (GROUND - 14) - bb[3]
            nod_out.append(shift_int(f, 0, dy))
        else:
            nod_out.append(f)
    nod_durs = [150, 150, 155, 165, 175, 195, 195, 195, 185, 105, 110, 170, 170, 160, 160, 160]
    save_webp(nod_out, nod_durs, 1, os.path.join(OUT_DIR, "action_nod_off.webp"))

    # 13. dance_petal_shake (16f, 1008ms): clean green spill & tiny <=10px specks (keep all petals)
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=10) for f in load_rgba_frames(os.path.join(SRC_DIR, "dance_petal_shake.webp"))]
    save_webp(frs, [63] * len(frs), 0, os.path.join(OUT_DIR, "dance_petal_shake.webp"))

    # 14. dance_frolic (16f, 1008ms): clean green edge spill
    frs = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "dance_frolic.webp"))]
    save_webp(frs, [63] * len(frs), 0, os.path.join(OUT_DIR, "dance_frolic.webp"))

    # 15. action_sneeze (16f, 1848ms): clean green edge spill + expressive inhale/achoo timing
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=10) for f in load_rgba_frames(os.path.join(SRC_DIR, "action_sneeze.webp"))]
    sn_durs = [115, 115, 120, 130, 140, 130, 85, 90, 120, 120, 120, 115, 120, 110, 110, 108]
    save_webp(frs, sn_durs, 1, os.path.join(OUT_DIR, "action_sneeze.webp"))

    # 16. action_graze_nibble (16f, 2600ms): gentle blue-screen despill (preserving green grass!) + clean tiny specks
    frs = [drop_tiny_specks(decontaminate_edges(f, despill="blue"), max_size=15) for f in load_rgba_frames(os.path.join(SRC_DIR, "action_graze_nibble.webp"))]
    save_webp(frs, [162] * 15 + [170], 1, os.path.join(OUT_DIR, "action_graze_nibble.webp"))

    # 17. action_butterfly_watch (16f, 2800ms): clean green spill on butterfly wings (all 13/16 frames)
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=10) for f in load_rgba_frames(os.path.join(SRC_DIR, "action_butterfly_watch.webp"))]
    save_webp(frs, [175] * len(frs), 1, os.path.join(OUT_DIR, "action_butterfly_watch.webp"))

    # 18. dance_foreleg_stamp (16f, 1000ms): clean green spill & preserve hoof stamp petals
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=10) for f in load_rgba_frames(os.path.join(SRC_DIR, "dance_foreleg_stamp.webp"))]
    save_webp(frs, [62] * 15 + [70], 0, os.path.join(OUT_DIR, "dance_foreleg_stamp.webp"))

    # 19. action_play_kick (16f, 1848ms): clean green spill + snappy double-kick timing
    frs = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "action_play_kick.webp"))]
    pk_durs = [115, 120, 125, 115, 95, 95, 100, 105, 110, 120, 120, 130, 130, 125, 125, 118]
    save_webp(frs, pk_durs, 1, os.path.join(OUT_DIR, "action_play_kick.webp"))

    # 20. action_run (16f, 1360ms exact): clean green spill; keep exact 1360ms for eased travel curve
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=12) for f in load_rgba_frames(os.path.join(SRC_DIR, "action_run.webp"))]
    save_webp(frs, [85] * len(frs), 1, os.path.join(OUT_DIR, "action_run.webp"))

    # Write refined character.json (adds "Take Down" name + eased non-sliding action_run travel)
    manifest = {
        "name": "Deerling (Spring)",
        "height": 150,
        "facing": "right",
        "removeBackground": False,
        "clips": {
            "idle": {"file": "idle.webp", "anchor": ANCHOR, "loop": True},
            "sit": {"file": "sit.webp", "anchor": ANCHOR, "loop": True},
            "walk": {"file": "walk.webp", "anchor": ANCHOR, "loop": True},
            "sleep": {"file": "sleep.webp", "anchor": ANCHOR, "loop": True},
            "dance_happy": {"file": "dance_happy.webp", "anchor": ANCHOR, "loop": True},
            "dance_spin": {"file": "dance_spin.webp", "anchor": ANCHOR, "loop": True},
            "dance_trot_happy": {"file": "dance_trot_happy.webp", "anchor": ANCHOR, "loop": True},
            "dance_bounce": {"file": "dance_bounce.webp", "anchor": ANCHOR, "loop": True},
            "action_sig_take_down": {"file": "action_sig_take_down.webp", "anchor": ANCHOR, "name": "Take Down", "loop": False},
            "dance_zoomies": {"file": "dance_zoomies.webp", "anchor": ANCHOR, "loop": True},
            "dance_star_jump": {"file": "dance_star_jump.webp", "anchor": ANCHOR, "loop": True},
            "action_nod_off": {"file": "action_nod_off.webp", "anchor": ANCHOR, "loop": False},
            "dance_petal_shake": {"file": "dance_petal_shake.webp", "anchor": ANCHOR, "loop": True, "name": "Petal Shake"},
            "dance_frolic": {"file": "dance_frolic.webp", "anchor": ANCHOR, "loop": True, "name": "Frolic"},
            "action_sneeze": {"file": "action_sneeze.webp", "anchor": ANCHOR, "loop": False, "name": "Sneeze"},
            "action_graze_nibble": {"file": "action_graze_nibble.webp", "anchor": ANCHOR, "loop": False, "name": "Graze & Nibble"},
            "action_butterfly_watch": {"file": "action_butterfly_watch.webp", "anchor": ANCHOR, "loop": False, "name": "Butterfly Watch"},
            "dance_foreleg_stamp": {"file": "dance_foreleg_stamp.webp", "anchor": ANCHOR, "loop": True, "name": "Foreleg Stamp"},
            "action_play_kick": {"file": "action_play_kick.webp", "anchor": ANCHOR, "loop": False, "name": "Play Kick"},
            "action_run": {
                "file": "action_run.webp",
                "anchor": ANCHOR,
                "loop": False,
                "name": "Run",
                "travel": [
                    [0.0, 0.0],
                    [0.085, 0.0],
                    [0.17, 0.12],
                    [1.02, 2.02],
                    [1.19, 2.2],
                    [1.36, 2.2],
                ],
            },
        },
    }
    with open(os.path.join(OUT_DIR, "character.json"), "w", encoding="utf-8") as fh:
        json.dump(manifest, fh, indent=2)
        fh.write("\n")
    print("  wrote character.json")


if __name__ == "__main__":
    main()
