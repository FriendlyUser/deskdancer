#!/usr/bin/env python3
"""Imports a DeskDancer v2.0 character pack (Google Drive or local folder) into native
characters/<slug>/ format: animated .webp clips + character.json + _source/README.md
+ docs/<slug>.png showcase strip.

Examples:
    python tools/import_v2_pack.py pikachu --drive-id 1lwr748LoH-B7PU-R-_rHdG7F_8vUpRlx
    python tools/import_v2_pack.py bulbasaur --local ./downloads/bulbasaur
    python tools/import_v2_pack.py pikachu --drive-id ... --extra-clips-json extra.json

Only animated WebPs needed by the runtime are copied (no strips/, mp4/, stand.png, or
_source/previews/*.gif) so the repo stays lean and DeskDancer never misreads extra PNGs
as dance clips.
"""
import argparse
import json
import os
import re
import shutil
import tempfile
import urllib.request
from pathlib import Path

import numpy as np
from PIL import Image, ImageSequence

REPO_ROOT = Path(__file__).resolve().parent.parent

# Drive webp filename -> (target clip key, target filename, loop, display name or None)
CLIP_MAP = (
    ("idle.webp", "idle", "idle.webp", True, None),
    ("walk.webp", "walk", "walk.webp", True, None),
    ("sit.webp", "sit", "sit.webp", True, None),
    ("nap.webp", "sleep", "sleep.webp", True, None),
    ("dance.webp", "dance", "dance.webp", True, "Dance"),
    ("happy_bounce.webp", "dance_happy_bounce", "dance_happy_bounce.webp", True, "Happy Bounce"),
    ("spin.webp", "dance_spin", "dance_spin.webp", True, "Spin"),
    ("star_jump.webp", "dance_star_jump", "dance_star_jump.webp", True, "Star Jump"),
    ("look_around.webp", "action_look_around", "action_look_around.webp", False, "Look Around"),
    ("yawn.webp", "action_yawn", "action_yawn.webp", False, "Yawn"),
)

SHOWCASE_KEYS = ("idle", "walk", "sit", "dance", "dance_star_jump")


def list_drive_entries(folder_id: str) -> dict[str, str]:
    url = f"https://drive.google.com/embeddedfolderview?id={folder_id}#list"
    req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
    html = urllib.request.urlopen(req, timeout=20).read().decode("utf-8", "ignore")
    entries: dict[str, str] = {}
    pat = re.compile(
        r'href="https://drive\.google\.com/(?:drive/folders|file/d)/([a-zA-Z0-9_-]+)(?:/view)?[^"]*"[^>]*>'
        r'[\s\S]{0,600}?class="flip-entry-title">([^<]+)<'
    )
    for m in pat.finditer(html):
        entries[m.group(2).strip()] = m.group(1)
    return entries


def download_drive_file(file_id: str, dest: Path) -> None:
    url = f"https://drive.google.com/uc?export=download&id={file_id}"
    req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
    data = urllib.request.urlopen(req, timeout=60).read()
    # If Google Drive returns an HTML interstitial instead of binary, fall back to gdown.
    if data[:15].lstrip().lower().startswith((b"<!doctype html", b"<html")):
        import gdown

        gdown.download(id=file_id, output=str(dest), quiet=True)
        return
    dest.write_bytes(data)


def fetch_drive_pack(folder_id: str, staging: Path) -> Path:
    top = list_drive_entries(folder_id)
    if "manifest.json" not in top or "webp" not in top:
        raise RuntimeError(f"Drive folder {folder_id} missing manifest.json or webp/")
    download_drive_file(top["manifest.json"], staging / "manifest.json")
    if "_source" in top:
        src_entries = list_drive_entries(top["_source"])
        if "qa_report.json" in src_entries:
            (staging / "_source").mkdir(parents=True, exist_ok=True)
            download_drive_file(src_entries["qa_report.json"], staging / "_source" / "qa_report.json")
    webp_dir = staging / "webp"
    webp_dir.mkdir(parents=True, exist_ok=True)
    webp_entries = list_drive_entries(top["webp"])
    needed = {src_name for src_name, *_ in CLIP_MAP}
    for fname in sorted(needed):
        if fname in webp_entries:
            download_drive_file(webp_entries[fname], webp_dir / fname)
            print(f"  downloaded webp/{fname} ({(webp_dir / fname).stat().st_size // 1024} KB)")
    return staging


def analyze_webp(path: Path) -> dict:
    with Image.open(path) as im:
        frames = [f.convert("RGBA") for f in ImageSequence.Iterator(im)]
    if not frames:
        raise RuntimeError(f"{path} has no frames")
    w, h = frames[0].size
    bottoms = []
    centers_x = []
    widths = []
    heights = []
    magenta_px = 0
    for f in frames:
        arr = np.asarray(f)
        alpha = arr[..., 3]
        ys, xs = np.nonzero(alpha > 16)
        if len(xs) == 0:
            continue
        bottoms.append(int(ys.max()))
        centers_x.append(float((xs.min() + xs.max()) * 0.5))
        widths.append(int(xs.max() - xs.min() + 1))
        heights.append(int(ys.max() - ys.min() + 1))
        solid = alpha > 128
        m = solid & (arr[..., 0] > 220) & (arr[..., 1] < 40) & (arr[..., 2] > 220)
        magenta_px += int(m.sum())
    if not bottoms:
        raise RuntimeError(f"{path} is completely transparent")
    return {
        "frames": len(frames),
        "size": (w, h),
        "anchor": [round(float(np.median(centers_x)), 1), round(float(np.median(bottoms)) + 1.0, 1)],
        "median_box": (round(float(np.median(widths)), 1), round(float(np.median(heights)), 1)),
        "magenta_px": magenta_px,
        "first_frame": frames[0],
        "mid_frame": frames[len(frames) // 2],
        "peak_frame": frames[min(len(frames) - 1, max(0, round(len(frames) * 0.42)))],
        "frames_sample": [frames[i] for i in np.linspace(0, len(frames) - 1, min(6, len(frames)), dtype=int)],
    }


def save_contact_strip(frames: list[Image.Image], dest: Path) -> None:
    cell = 160
    sheet = Image.new("RGBA", (cell * len(frames), cell), (42, 46, 58, 255))
    for i, fr in enumerate(frames):
        t = fr.copy()
        t.thumbnail((cell - 12, cell - 12), Image.LANCZOS)
        sheet.alpha_composite(t, (i * cell + (cell - t.width) // 2, cell - 6 - t.height))
    dest.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(dest)


def save_showcase(pose_frames: dict[str, Image.Image], dest: Path) -> None:
    tiles = []
    for key in SHOWCASE_KEYS:
        if key not in pose_frames:
            continue
        fr = pose_frames[key]
        arr = np.asarray(fr)
        ys, xs = np.nonzero(arr[..., 3] > 16)
        if len(xs) == 0:
            continue
        crop = fr.crop((int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1))
        tiles.append(crop)
    if not tiles:
        return
    target_h = 220
    pad_x, pad_y = 22, 18
    scaled = []
    for t in tiles:
        scale = target_h / max(1, t.height)
        nw = max(1, round(t.width * scale))
        scaled.append(t.resize((nw, target_h), Image.LANCZOS))
    total_w = sum(im.width for im in scaled) + pad_x * (len(scaled) + 1)
    canvas = Image.new("RGBA", (total_w, target_h + pad_y * 2), (24, 28, 38, 255))
    x = pad_x
    for im in scaled:
        canvas.alpha_composite(im, (x, pad_y))
        x += im.width + pad_x
    dest.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(dest)


def import_pack(slug: str, src_dir: Path, drive_id: str | None, extra_clips: dict, allow_v1: bool,
                strip_out: Path | None, facing: str = "right") -> None:
    manifest_path = src_dir / "manifest.json"
    if not manifest_path.exists():
        raise RuntimeError(f"Missing {manifest_path}")
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    version = manifest.get("version", "unknown")
    name = manifest.get("name", slug.capitalize())
    dex_id = manifest.get("dexId")
    if version != "2.0-universal-color-locked":
        msg = f"[{slug}] manifest version is '{version}', expected '2.0-universal-color-locked'"
        if not allow_v1:
            raise RuntimeError(msg)
        print("WARNING:", msg)

    qa_path = src_dir / "_source" / "qa_report.json"
    qa_summary = "not provided"
    if qa_path.exists():
        qa = json.loads(qa_path.read_text(encoding="utf-8"))
        all_passed = qa.get("all_passed")
        chroma = qa.get("turnaround_residual_chroma_pct", qa.get("turnaround_residual_magenta_pct"))
        qa_summary = f"all_passed={all_passed}, turnaround_chroma={chroma}%"
        if not all_passed:
            msg = f"[{slug}] qa_report.json reports all_passed={all_passed}"
            if not allow_v1:
                raise RuntimeError(msg)
            print("WARNING:", msg)

    pack_dir = REPO_ROOT / "characters" / slug
    pack_dir.mkdir(parents=True, exist_ok=True)
    src_meta_dir = pack_dir / "_source"
    src_meta_dir.mkdir(parents=True, exist_ok=True)

    clips_json: dict[str, dict] = {}
    pose_frames: dict[str, Image.Image] = {}
    total_bytes = 0
    print(f"Importing {slug} ({name}, #{dex_id}, {version}, {qa_summary})")

    for src_name, key, dst_name, loop, label in CLIP_MAP:
        src_file = src_dir / "webp" / src_name
        if not src_file.exists():
            print(f"  skip missing {src_name}")
            continue
        dst_file = pack_dir / dst_name
        shutil.copy2(src_file, dst_file)
        info = analyze_webp(dst_file)
        total_bytes += dst_file.stat().st_size
        pose_frames[key] = info["first_frame"] if key == "idle" else info["peak_frame"]
        entry: dict = {"file": dst_name, "anchor": info["anchor"], "loop": loop}
        if label:
            entry["name"] = label
        clips_json[key] = entry
        bw, bh = info["median_box"]
        print(f"  {key:20s} <- {src_name:18s} {info['frames']:2d}f box={bw:5.1f}x{bh:5.1f} anchor={info['anchor']} magenta={info['magenta_px']}")
        if key == "walk" and strip_out is not None:
            save_contact_strip(info["frames_sample"], strip_out / f"{slug}_walk_strip.png")

    for extra_key, extra_val in extra_clips.items():
        clips_json[extra_key] = extra_val
        print(f"  + extra clip '{extra_key}' -> {extra_val.get('file')}")

    char_json = {
        "name": name,
        "height": 150,
        "facing": facing,
        "removeBackground": False,
        "clips": clips_json,
    }
    (pack_dir / "character.json").write_text(json.dumps(char_json, indent=2) + "\n", encoding="utf-8")

    # Save showcase strip in docs/<slug>.png
    save_showcase(pose_frames, REPO_ROOT / "docs" / f"{slug}.png")

    # Save provenance note in characters/<slug>/_source/README.md (excluded from builds)
    origin_line = (
        f"Google Drive `gen1/{slug}` (`{drive_id}`)"
        if drive_id
        else f"Local pack directory `{src_dir}`"
    )
    rebuild_cmd = (
        f"python3 tools/import_v2_pack.py {slug} --drive-id {drive_id}"
        if drive_id
        else f"python3 tools/import_v2_pack.py {slug} --local <path>"
    )
    readme_text = (
        f"# {name} (`{slug}`)\n\n"
        f"- **Source:** {origin_line}\n"
        f"- **Manifest version:** `{version}`\n"
        f"- **Dex ID:** `{dex_id}`\n"
        f"- **QA baseline:** `{qa_summary}`\n"
        f"- **Imported runtime assets:** Animated `.webp` clips + `character.json` only "
        f"({total_bytes / (1024 * 1024):.1f} MB; `strips/`, `mp4/`, and preview GIFs pruned).\n\n"
        f"Rebuild with:\n\n```bash\n{rebuild_cmd}\n```\n\n"
        f"Note: `_source/` is excluded from desktop and Android builds by "
        f"`packaging/DeploymentPack.targets`.\n"
    )
    (src_meta_dir / "README.md").write_text(readme_text, encoding="utf-8")
    print(f"Done: characters/{slug}/ ({total_bytes / (1024 * 1024):.1f} MB) + docs/{slug}.png")


def main() -> None:
    parser = argparse.ArgumentParser(description="Import a v2.0 character pack into DeskDancer.")
    parser.add_argument("slug", help="Target folder name under characters/<slug>/")
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--drive-id", help="Google Drive folder ID for the pack")
    source.add_argument("--local", type=Path, help="Local directory containing manifest.json and webp/")
    parser.add_argument("--extra-clips-json", type=Path, help="JSON file of extra clip entries to merge")
    parser.add_argument("--facing", choices=("right", "left"), default="right", help="Direction the source artwork faces")
    parser.add_argument("--allow-v1", action="store_true", help="Allow non-v2.0 manifests or failed QA with warnings")
    parser.add_argument("--walk-strip-dir", type=Path, help="Optional directory to save <slug>_walk_strip.png for QA")
    args = parser.parse_args()

    extra = json.loads(args.extra_clips_json.read_text(encoding="utf-8")) if args.extra_clips_json else {}
    if args.drive_id:
        with tempfile.TemporaryDirectory(prefix=f"dd_import_{args.slug}_") as tmp:
            staged = fetch_drive_pack(args.drive_id, Path(tmp))
            import_pack(args.slug, staged, args.drive_id, extra, args.allow_v1, args.walk_strip_dir, args.facing)
    else:
        import_pack(args.slug, args.local.resolve(), None, extra, args.allow_v1, args.walk_strip_dir, args.facing)


if __name__ == "__main__":
    main()
