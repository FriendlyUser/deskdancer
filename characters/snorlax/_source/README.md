# How Snorlax was made

Snorlax is drawn in 3D by `make_frames.py`, following the same procedural signed-distance
raymarching pipeline as Munchlax (`characters/munchlax/_source/make_frames.py`). No external
mesh or sprite image is loaded at build time: Snorlax's head dome, ears, beanbag torso,
sweeping arms, five distal paw claws, plump cushioned feet with warm-brown oval sole pads,
three conical toe claws, carved open mouth, lower underbite fangs, and food props (apples,
berry bowl, Oran/Sitrus berries) are evaluated directly as smooth 3D solids and shaded with
studio key lighting, ambient occlusion, soft cast shadows, and a directional upper-left
sunlight rim.

Because this folder starts with `_`, DeskDancer ignores it at runtime.

## Rebuilding the animations

```bash
pip install numpy pillow
python3 make_frames.py
```

Useful commands:
- `python3 make_frames.py` — rebuilds all 19 `.webp` clips and `../character.json`
- `python3 make_frames.py idle walk` — rebuilds only the named clips while keeping the rest
- `python3 make_frames.py --sheet` — also writes `sheet.png` (contact sheet across all built clips)
- `python3 make_frames.py --turn` — writes `turn.png` (8-angle 360-degree turnaround)
- `python3 make_frames.py --showcase` — writes `showcase.png` (8-pose showcase strip)
- `SNORLAX_SS=1 python3 make_frames.py walk` — fast draft preview at 1x supersampling (default is `SNORLAX_SS=3`)
