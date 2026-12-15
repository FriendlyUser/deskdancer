#!/usr/bin/env python3
"""Refine all 16 Alolan Vulpix animations for DeskDancer.

Fixes applied over the 2026-12-13 pack:
- Strips exterior white/mottled-grey cutout halos on walk (formerly run), sit,
  sleep and action_mousing_dive while preserving crisp dark lineart and snow puffs.
- Despills green chroma fringe and decontaminates outer anti-aliased edges across
  all clips (hue-safe for Alolan Vulpix's icy cyan paws and ice ribbon).
- Removes double-exposed ghost dissolve seam frames on all 6 loop dances.
- Fixes dance_zoomies floating 183px above the floor, dance floating 33px above
  the floor, dance_prance floating 16px above the floor, and restores the airborne
  parabolic leap arc on action_mousing_dive.
- Renormalises dances on standing/contact frames onto scale 1.0 (512 canvas,
  anchor [256, 495], grounded feet at y=490, centred on x=256), keeping native-small
  clips (dance_zoomies, action_nod_off) un-upscaled with exact integer shifts.
- Converts sleep.webp to the clean, seamless 9-frame curled-asleep breathing loop
  so Vulpix stays asleep throughout DeskDancer's nap state.
- Replaces orphaned walk.webp + run.webp alias with a single canonical walk.webp,
  fixes WebP one-shot loop flags on action_nod_off and action_groom_paw, and
  smooths uneven micro-stutter frame timings.
"""

import json
import os
import statistics
import struct
import sys
import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
PACK_DIR = os.path.dirname(SCRIPT_DIR)
SRC_DIR = sys.argv[1] if len(sys.argv) > 1 else PACK_DIR
OUT_DIR = sys.argv[2] if len(sys.argv) > 2 else PACK_DIR

TARGET_H = 266.0
GROUND = 490
CENTRE_X = 256
ANCHOR = [256, 495]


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


def decontaminate_edges(arr, despill="green"):
    """Despill chroma fringe and replace outer faint-alpha RGB from nearest outline."""
    out = arr.copy()
    r = out[:, :, 0].astype(np.float32)
    g = out[:, :, 1].astype(np.float32)
    b = out[:, :, 2].astype(np.float32)
    a = out[:, :, 3].astype(np.float32)

    if despill == "green":
        # Drop clearly leftover chroma-green fringe/pocket pixels
        near_trans = ndimage.binary_dilation(a < 235, iterations=2)
        strong_green = (a > 0) & (g > r + 22) & (g > b + 18) & (g > 60)
        a[strong_green & (near_trans | (a < 235))] = 0
        # Hue-safe green despill: cyan has B >= G so max(R, B) preserves cyan completely
        max_rb = np.maximum(r, b)
        spill = np.maximum(0.0, g - max_rb)
        rim = ndimage.binary_dilation(a < 245, iterations=4)
        mask_sp = (a > 0) & ((rim & (spill > 0)) | (spill > 10))
        g[mask_sp] = max_rb[mask_sp]
        out[:, :, 1] = np.clip(np.round(g), 0, 255).astype(np.uint8)

    out[:, :, 3] = np.clip(np.round(a), 0, 255).astype(np.uint8)

    # Pull faint outer fringe RGB (1 <= a < 160) from nearest outline/solid pixel (a >= 180)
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


def clean_halo(arr, bg_mode="grey", max_peel=3, drop_speck_px=24):
    """Peel white or mottled-grey background halo outside dark outlines."""
    rgba = arr.copy()
    r = rgba[:, :, 0].astype(np.float32)
    g = rgba[:, :, 1].astype(np.float32)
    b = rgba[:, :, 2].astype(np.float32)
    a = rgba[:, :, 3].astype(np.float32)
    lum = (r + g + b) / 3.0
    sat = np.maximum(np.maximum(r, g), b) - np.minimum(np.minimum(r, g), b)

    bg = a < 20
    dark_outline = (a >= 140) & (lum < 145)
    cool_blue = (b - r) > 16
    dist_bg = ndimage.distance_transform_edt(~bg)
    near_bg = (dist_bg > 0) & (dist_bg <= max_peel + 0.5)
    near_dark = ndimage.distance_transform_edt(~dark_outline) <= 3.5

    if bg_mode == "white":
        is_halo = ((lum > 140) & (sat < 40) & (~cool_blue)) | ((a < 235) & (lum > 125))
    else:
        # Alolan Vulpix has zero warm tan/brown pixels; anything warm-tan (R > B + 12) near bg is leftover mottled backdrop dirt
        warm_tan = (r - b) > 12
        is_halo = ((lum > 112) & (sat < 46) & ((b - r) < 12)) | ((a < 235) & (lum > 108) & ((b - r) < 12)) | warm_tan

    # Also allow peeling warm-tan dirt clumps up to 10px from bg (catches tan dirt stuck inside snow splashes/paws)
    if bg_mode == "grey":
        warm_tan = (r - b) > 12
        peel_cand = bg | (near_bg & near_dark & is_halo) | ((dist_bg <= 10.5) & warm_tan)
    else:
        peel_cand = bg | (near_bg & near_dark & is_halo)
    lab, _ = ndimage.label(peel_cand)
    bg_labels = set(np.unique(lab[bg])) - {0}
    peeled = np.isin(lab, list(bg_labels))
    fg = ~peeled

    # Drop tiny detached specks and warm-brown background crumbs left outside the body
    flab, nc = ndimage.label(fg)
    if nc > 1:
        sz = ndimage.sum(fg, flab, range(1, nc + 1))
        lg = int(np.argmax(sz)) + 1
        objs = ndimage.find_objects(flab)
        for i in range(1, nc + 1):
            if i == lg:
                continue
            s = objs[i - 1]
            comp = flab[s] == i
            mean_lum = float(lum[s][comp].mean())
            mean_br = float((b[s] - r[s])[comp].mean())
            # Keep genuine cool/bright snow puffs (> drop_speck_px & pale cool-white), drop tiny or warm dirt specks
            if sz[i - 1] <= drop_speck_px or not (mean_lum > 175 and mean_br > -4):
                fg[flab == i] = False

    new_a = a.copy()
    new_a[~fg] = 0
    was_peeled_adj = ndimage.binary_dilation(peeled & ~bg, iterations=2)
    border_zone = ndimage.binary_dilation(~fg, iterations=2) & ndimage.binary_dilation(fg, iterations=1)
    smooth_fg_a = np.asarray(
        Image.fromarray((fg.astype(np.uint8) * 255)).filter(ImageFilter.GaussianBlur(0.6))
    ).astype(np.float32)
    mask_blend = border_zone & was_peeled_adj
    new_a[mask_blend] = smooth_fg_a[mask_blend]

    out = rgba.copy()
    out[:, :, 3] = np.clip(np.round(new_a), 0, 255).astype(np.uint8)
    return decontaminate_edges(out, despill="green")


def drop_tiny_specks(arr, max_size=14, max_dist=None, drop_all_extras_under=0):
    """Remove tiny stray disconnected specks while keeping intentional sparkles/snow."""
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
        if sz[i - 1] <= max_size or (drop_all_extras_under > 0 and sz[i - 1] <= drop_all_extras_under) or (max_dist is not None and dmin > max_dist):
            out[lab == i] = 0
    return out


def shift_int(arr, dx, dy):
    """Exact integer translation on a 512x512 RGBA canvas with zero resampling blur."""
    H, W = arr.shape[:2]
    dst = np.zeros_like(arr)
    sx0 = max(0, -dx)
    sy0 = max(0, -dy)
    sx1 = min(W, W - dx)
    sy1 = min(H, H - dy)
    if sx1 > sx0 and sy1 > sy0:
        dst[sy0 + dy:sy1 + dy, sx0 + dx:sx1 + dx] = arr[sy0:sy1, sx0:sx1]
    return dst


def transform_single(frames, scale, ref_indices, target_cx=CENTRE_X, target_bot=GROUND, post_decontam=True):
    """Apply one uniform scale + offset to every frame, anchored on grounded reference frames."""
    bbs = [main_comp_bbox(f) for f in frames]
    ref = [bbs[i] for i in ref_indices]
    med_cx = statistics.median((b[0] + b[2]) / 2.0 for b in ref)
    med_bot = statistics.median(b[3] for b in ref)
    tx = target_cx - med_cx * scale
    ty = target_bot - med_bot * scale

    out = []
    for arr in frames:
        im = Image.fromarray(arr, "RGBA")
        b = im.getchannel("A").getbbox()
        if b is None:
            out.append(Image.new("RGBA", (512, 512), (0, 0, 0, 0)))
            continue
        pad = 6
        x0 = max(0, b[0] - pad)
        y0 = max(0, b[1] - pad)
        x1 = min(im.width, b[2] + pad)
        y1 = min(im.height, b[3] + pad)
        crop = im.crop((x0, y0, x1, y1))
        nw = max(1, int(round(crop.width * scale)))
        nh = max(1, int(round(crop.height * scale)))
        rs = crop.resize((nw, nh), Image.LANCZOS)
        dx = int(round(x0 * scale + tx))
        dy = int(round(y0 * scale + ty))
        cnv = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
        cnv.alpha_composite(rs, (dx, dy))
        arr2 = np.asarray(cnv).copy()
        if post_decontam:
            arr2 = decontaminate_edges(arr2, despill="green")
        out.append(Image.fromarray(arr2, "RGBA"))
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
    # Verify ANMF header count and durations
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
    print(f"Refining Vulpix from {SRC_DIR} -> {OUT_DIR}")

    # 1. idle (49f): green despill + exact integer centre on x=256, bot=490
    frs = [decontaminate_edges(f) for f in load_rgba_frames(os.path.join(SRC_DIR, "idle.webp"))]
    frs = [shift_int(f, -4, +1) for f in frs]
    save_webp(frs, [85] * len(frs), 0, os.path.join(OUT_DIR, "idle.webp"))

    # 2. walk (rebuilt from run.webp 9f): strip mottled-grey halo, clean specks,
    #    scale 0.94 to match idle head/body proportions, ground contact frames on y=490
    raw_run = load_rgba_frames(os.path.join(SRC_DIR, "run.webp"))
    frs = [clean_halo(f, bg_mode="grey", max_peel=3, drop_speck_px=30) for f in raw_run]
    # Remove any detached debris specks (keep main body + clean attached snow kicks only)
    frs = [drop_tiny_specks(f, max_size=260) for f in frs]
    imgs = transform_single(frs, scale=0.94, ref_indices=[1, 3, 4, 8], target_cx=CENTRE_X, target_bot=GROUND)
    # Keep f7 landing snow splash resting on the floor rather than dipping below anchor y=495
    walk_out = []
    for im in imgs:
        arr = np.asarray(im).copy()
        bb = main_comp_bbox(arr)
        if bb[3] > GROUND + 2:
            arr = shift_int(arr, 0, (GROUND + 2) - bb[3])
        walk_out.append(arr)
    save_webp(walk_out, [100] * len(walk_out), 0, os.path.join(OUT_DIR, "walk.webp"))

    # 3. sit (4f -> 5f smooth cycle [0,1,2,1,3]): strip mottled-grey halo, centre x=256, bot=490
    raw_sit = load_rgba_frames(os.path.join(SRC_DIR, "sit.webp"))
    clean_sit = [clean_halo(f, bg_mode="grey", max_peel=3, drop_speck_px=24) for f in raw_sit]
    clean_sit = [shift_int(f, -4, 0) for f in clean_sit]
    sit_seq = [clean_sit[0], clean_sit[1], clean_sit[2], clean_sit[1], clean_sit[3]]
    save_webp(sit_seq, [720, 420, 180, 320, 720], 0, os.path.join(OUT_DIR, "sit.webp"))

    # 4. sleep (9f curled-asleep breathing loop from asleep sheet f9..f17):
    #    strip 100% pure-white sticker halo, bottom-align & smooth-centre on x=256, bot=490
    raw_sleep = load_rgba_frames(os.path.join(SRC_DIR, "sleep.webp"))
    asleep_frs = [clean_halo(f, bg_mode="white", max_peel=3, drop_speck_px=24) for f in raw_sleep[9:18]]
    sleep_out = []
    for f in asleep_frs:
        bb = main_comp_bbox(f)
        dx = int(round(CENTRE_X - (bb[0] + bb[2]) / 2.0))
        dy = int(round(GROUND - bb[3]))
        sleep_out.append(shift_int(f, dx, dy))
    save_webp(sleep_out, [360] * len(sleep_out), 0, os.path.join(OUT_DIR, "sleep.webp"))

    # 5. dance (Happy Leaps, drop ghost f16 -> 16f): clean stray floor specks,
    #    normalise to scale=1.0, ground contact frames f4..f10 on y=490
    raw_dance = load_rgba_frames(os.path.join(SRC_DIR, "dance.webp"))[:-1]
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=220) for f in raw_dance]
    imgs = transform_single(frs, scale=0.730, ref_indices=[4, 5, 6, 7, 8, 9, 10], target_cx=CENTRE_X, target_bot=GROUND)
    save_webp(imgs, [80] * len(imgs), 0, os.path.join(OUT_DIR, "dance.webp"))

    # 6. dance_happy (Play Bow, drop ghost f20 -> 20f): standing-normalise on f0, f9, f19 to scale=1.0
    raw_dh = load_rgba_frames(os.path.join(SRC_DIR, "dance_happy.webp"))[:-1]
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=20) for f in raw_dh]
    stand_h = statistics.median(main_comp_bbox(frs[i])[3] - main_comp_bbox(frs[i])[1] for i in [0, 9, 19])
    imgs = transform_single(frs, scale=TARGET_H / stand_h, ref_indices=[0, 9, 19], target_cx=CENTRE_X, target_bot=GROUND)
    save_webp(imgs, [95] * len(imgs), 0, os.path.join(OUT_DIR, "dance_happy.webp"))

    # 7. dance_spin (drop ghost f20 -> 20f): standing-normalise to scale=1.0
    raw_ds = load_rgba_frames(os.path.join(SRC_DIR, "dance_spin.webp"))[:-1]
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=20) for f in raw_ds]
    stand_h = statistics.median(main_comp_bbox(frs[i])[3] - main_comp_bbox(frs[i])[1] for i in [0, 1, 19])
    imgs = transform_single(frs, scale=TARGET_H / stand_h, ref_indices=[0, 1, 19], target_cx=CENTRE_X, target_bot=GROUND)
    save_webp(imgs, [85] * len(imgs), 0, os.path.join(OUT_DIR, "dance_spin.webp"))

    # 8. dance_star_jump (25f): strong green despill (preserving golden stars), centre x=256, bot=490
    raw_star = load_rgba_frames(os.path.join(SRC_DIR, "dance_star_jump.webp"))
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=8) for f in raw_star]
    frs = [shift_int(f, -4, +1) for f in frs]
    save_webp(frs, [83] * len(frs), 0, os.path.join(OUT_DIR, "dance_star_jump.webp"))

    # 9. dance_snow_shake (drop ghost f24 -> 24f): standing-normalise to scale=1.0, smooth shake timing
    raw_shake = load_rgba_frames(os.path.join(SRC_DIR, "dance_snow_shake.webp"))[:-1]
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=12) for f in raw_shake]
    stand_h = statistics.median(main_comp_bbox(frs[i])[3] - main_comp_bbox(frs[i])[1] for i in [0, 22, 23])
    imgs = transform_single(frs, scale=TARGET_H / stand_h, ref_indices=[0, 22, 23], target_cx=CENTRE_X, target_bot=GROUND)
    shake_durs = [90, 85, 85, 80, 65, 65, 65, 65, 65, 65, 70, 75, 80, 85, 85, 90, 90, 90, 90, 85, 85, 85, 85, 90]
    save_webp(imgs, shake_durs, 0, os.path.join(OUT_DIR, "dance_snow_shake.webp"))

    # 10. dance_zoomies (drop ghost f44 -> 44f): FIX 183px MID-AIR FLOAT!
    #     Keep native resolution (scale=1.384 in manifest), exact integer shift onto bot=491, cx=256!
    raw_zoom = load_rgba_frames(os.path.join(SRC_DIR, "dance_zoomies.webp"))[:-1]
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=12) for f in raw_zoom]
    bbs = [main_comp_bbox(f) for f in frs]
    g_bot = statistics.median(bbs[i][3] for i in [0, 1, 2, 3, 7, 8, 42, 43])
    g_cx = statistics.median((bbs[i][0] + bbs[i][2]) / 2.0 for i in [0, 42, 43])
    dx = int(round(CENTRE_X - g_cx))
    # At scale 1.384, anchor_y=495: want (495 - bot)*1.384 == (495 - 490)*1.0 = 5 => bot = 491.4 -> 491
    dy = int(round(491 - g_bot))
    print(f"  dance_zoomies integer shift: dx={dx:+d}, dy={dy:+d} (was bot={g_bot:.1f})")
    frs = [shift_int(f, dx, dy) for f in frs]
    save_webp(frs, [46] * len(frs), 0, os.path.join(OUT_DIR, "dance_zoomies.webp"))

    # 11. dance_prance (drop ghost f20 -> 20f): standing-normalise to scale=1.0, ground on y=490 (fixes -16px float!)
    raw_pr = load_rgba_frames(os.path.join(SRC_DIR, "dance_prance.webp"))[:-1]
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=20) for f in raw_pr]
    stand_h = statistics.median(main_comp_bbox(frs[i])[3] - main_comp_bbox(frs[i])[1] for i in [0, 18, 19])
    imgs = transform_single(frs, scale=TARGET_H / stand_h, ref_indices=[0, 1, 2, 18, 19], target_cx=CENTRE_X, target_bot=GROUND)
    save_webp(imgs, [85] * len(imgs), 0, os.path.join(OUT_DIR, "dance_prance.webp"))

    # 12. action_nod_off (52f): green despill, exact integer shift to floor bot=492 (at scale=1.608),
    #     fix WebP loop=1, smooth cozy comedic pacing (~5.1s instead of rushed 3.38s)
    raw_nod = load_rgba_frames(os.path.join(SRC_DIR, "action_nod_off.webp"))
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=12) for f in raw_nod]
    bbs = [main_comp_bbox(f) for f in frs]
    g_cx = statistics.median((bbs[i][0] + bbs[i][2]) / 2.0 for i in [0, 1, 50, 51])
    g_bot = statistics.median(bbs[i][3] for i in [0, 1, 50, 51])
    dx = int(round(CENTRE_X - g_cx))
    # At scale 1.608, anchor_y=495: want (495 - bot)*1.608 == 5 => bot = 491.9 -> 492
    dy = int(round(492 - g_bot))
    frs = [shift_int(f, dx, dy) for f in frs]
    nod_durs = (
        [85] * 6       # f0..f5: sit down
        + [95] * 6     # f6..f11: settle sitting
        + [110] * 6    # f12..f17: drowsy nodding off
        + [155] * 6    # f18..f23: cozy curled nap
        + [85] * 7     # f24..f30: stir & wake startled
        + [120] * 6    # f31..f36: big paw-up yawn & stretch
        + [90] * 7     # f37..f43: happy blink & recover
        + [80] * 8     # f44..f51: stand back up cleanly
    )
    save_webp(frs, nod_durs, 1, os.path.join(OUT_DIR, "action_nod_off.webp"))

    # 13. action_pounce (46f): strong green despill, clean tiny crumbs, centre x=256
    raw_po = load_rgba_frames(os.path.join(SRC_DIR, "action_pounce.webp"))
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=24) for f in raw_po]
    frs = [shift_int(f, -4, 0) for f in frs]
    save_webp(frs, [67] * len(frs), 1, os.path.join(OUT_DIR, "action_pounce.webp"))

    # 14. action_sig_ice_twirl (28f): hue-safe green despill preserving cyan ribbon & sparkles, centre x=256
    raw_ice = load_rgba_frames(os.path.join(SRC_DIR, "action_sig_ice_twirl.webp"))
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=6) for f in raw_ice]
    frs = [shift_int(f, -4, -1) for f in frs]
    save_webp(frs, [83] * len(frs), 1, os.path.join(OUT_DIR, "action_sig_ice_twirl.webp"))

    # 15. action_mousing_dive (9f): strip mottled-grey halo + restore parabolic fox-dive leap arc!
    raw_dive = load_rgba_frames(os.path.join(SRC_DIR, "action_mousing_dive.webp"))
    frs = [clean_halo(f, bg_mode="grey", max_peel=3, drop_speck_px=20) for f in raw_dive]
    # Parabolic vertical lift (negative dy = up in air): f3 takeoff, f4 high apex, f5 nose-dive
    lift_y = [0, 0, 0, -26, -78, -34, 0, 0, 0]
    dive_out = []
    for f, ly in zip(frs, lift_y):
        bb = main_comp_bbox(f)
        dx = int(round(CENTRE_X - (bb[0] + bb[2]) / 2.0))
        dy = int(round(GROUND - bb[3])) + ly
        dive_out.append(shift_int(f, dx, dy))
    dive_durs = [180, 150, 170, 125, 145, 115, 220, 180, 190]
    save_webp(dive_out, dive_durs, 1, os.path.join(OUT_DIR, "action_mousing_dive.webp"))

    # 16. action_groom_paw (48f): green despill, centre x=256, bot=490, fix loop=1, smooth timing
    raw_gr = load_rgba_frames(os.path.join(SRC_DIR, "action_groom_paw.webp"))
    frs = [drop_tiny_specks(decontaminate_edges(f), max_size=12) for f in raw_gr]
    frs = [shift_int(f, -4, +1) for f in frs]
    groom_durs = (
        [80] * 7       # f0..f6: sit down
        + [90] * 10    # f7..f16: raise and lick paw
        + [85] * 14    # f17..f30: wash ear & face
        + [80] * 6     # f31..f36: put paw down
        + [110] * 3    # f37..f39: happy satisfied smile
        + [75] * 8     # f40..f47: stand back up cleanly
    )
    save_webp(frs, groom_durs, 1, os.path.join(OUT_DIR, "action_groom_paw.webp"))

    # Remove superseded run.webp if writing in place
    old_run = os.path.join(OUT_DIR, "run.webp")
    if os.path.exists(old_run) and os.path.abspath(OUT_DIR) == os.path.abspath(PACK_DIR):
        os.remove(old_run)
        print("  removed superseded run.webp (canonical walk.webp replaces it)")

    # Write clean character.json
    manifest = {
        "name": "Vulpix (Alolan)",
        "height": 150,
        "facing": "right",
        "removeBackground": False,
        "clips": {
            "idle": {"file": "idle.webp", "anchor": ANCHOR, "loop": True},
            "walk": {"file": "walk.webp", "anchor": ANCHOR, "loop": True},
            "sit": {"file": "sit.webp", "anchor": ANCHOR, "loop": True},
            "sleep": {"file": "sleep.webp", "anchor": ANCHOR, "loop": True},
            "dance": {"file": "dance.webp", "anchor": ANCHOR, "name": "Happy Leaps", "loop": True},
            "dance_happy": {"file": "dance_happy.webp", "anchor": ANCHOR, "loop": True},
            "dance_spin": {"file": "dance_spin.webp", "anchor": ANCHOR, "loop": True},
            "dance_star_jump": {"file": "dance_star_jump.webp", "anchor": ANCHOR, "name": "Star Jump", "loop": True},
            "dance_snow_shake": {"file": "dance_snow_shake.webp", "anchor": ANCHOR, "name": "Snow Shake", "loop": True},
            "dance_zoomies": {"file": "dance_zoomies.webp", "anchor": ANCHOR, "name": "Zoomies", "loop": True, "scale": 1.384},
            "dance_prance": {"file": "dance_prance.webp", "anchor": ANCHOR, "name": "Prance", "loop": True},
            "action_nod_off": {"file": "action_nod_off.webp", "anchor": ANCHOR, "name": "Nod Off", "loop": False, "scale": 1.608},
            "action_pounce": {"file": "action_pounce.webp", "anchor": ANCHOR, "name": "Pounce", "loop": False},
            "action_sig_ice_twirl": {"file": "action_sig_ice_twirl.webp", "anchor": ANCHOR, "name": "Ice Twirl", "loop": False},
            "action_mousing_dive": {"file": "action_mousing_dive.webp", "anchor": ANCHOR, "name": "Mousing Dive", "loop": False},
            "action_groom_paw": {"file": "action_groom_paw.webp", "anchor": ANCHOR, "name": "Groom Paw", "loop": False},
        },
    }
    with open(os.path.join(OUT_DIR, "character.json"), "w", encoding="utf-8") as fh:
        json.dump(manifest, fh, indent=2)
        fh.write("\n")
    print("  wrote character.json")


if __name__ == "__main__":
    main()
