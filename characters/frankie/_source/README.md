# How Frankie was made

Frankie started as one picture, supplied by the owner of this project. The app never reads
this folder (its name starts with `_`); it is here so the animations can be changed and
rebuilt.

| File | What it is |
| --- | --- |
| `original.jpg` | The picture as received (1200 x 896), on white, with a shadow on the floor. |
| `cut_out.py` | Takes him off the white background, and the shadow with it, and saves `cutout.png`. |
| `cutout.png` | The result, the same size as the original, on a transparent background. |
| `make_frames.py` | Builds every animation and `character.json` from `cutout.png`. |

## Rebuilding

To change the animations, only the last step is needed:

```bash
pip install numpy pillow opencv-python-headless
python3 make_frames.py
```

It takes a minute or two and overwrites the clips and `character.json` in the folder
above. Then right-click the mate and choose **Character > Reload characters**.
`python3 make_frames.py --sheet` also saves `sheet.png` with every frame on one page,
`python3 make_frames.py idle dance_its_alive` rebuilds only the clips named, and
`python3 make_frames.py --parts` saves `parts.png`, the puppet's pieces pulled apart, which
is the quickest way to check a cut after moving it.

To redo `cutout.png` from the original as well:

```bash
python3 cut_out.py original.jpg cutout.png
```

The picture is big enough as it is (he is 788 pixels tall in it), so unlike Lyra and Sprig
it is not enlarged first.

## How it works

**Cut-out.** The picture is on plain white, so no model is needed: the white is filled in
from the edges. Under his boots is a soft grey shadow; below his ankles the fill also runs
through anything pale and grey, which takes the shadow with it and stops at the dark
outline of his boots. Each edge pixel is then split into how much of it is drawing and what
colour that drawing is, measured against the background beside it (white, or the shadow),
which keeps the smooth edges without leaving a pale fringe on a dark desktop.

**Cuts.** He is cut into a head, a body, two arms, a hand and two boots. Every cut that
could be was made along the middle of a line that is already in the drawing (under his
chin, between sleeve and coat, round the ragged end of his shirt cuff, along the zigzag
ends of his trousers), so both pieces keep half of the line and neither shows a raw edge.
A piece that lies under another is cut a pixel larger than the hole it leaves, so no
hairline shows between them. Standing still, the pieces go back together into the
picture as it was drawn, to within a few pixels along the cuts.

**Head.** Everything above his collar is one layer: hair, face, ears and all four bolts. It
tips and nods about a point on his neck, and for one action it comes right off. What it hid
is drawn in: a short neck, stitched round like the rest of him.

**Face.** The eyes and mouth are painted out with skin that blends in from all round their
edges, then redrawn: blinks squeeze the drawn eye shut, closed and smiling (`^ ^`) eyes are
drawn as tapered strokes, and wide eyes are the drawn ones a little larger. The smile as
drawn can be swapped for a laugh with his tongue showing, a small "o", a short flat line
or a gritted zigzag.

**Hair.** A smooth warp stretches everything above his hairline upwards and outwards, more
the higher it is, which stands his hair on end without touching his face.

**Arms.** Each arm turns at its shoulder. Where an arm leaves the coat the drawing has no
line, only cloth, so the arm takes a strip of coat with it there, fading out, and the strip
is only drawn where it lies on his body: nothing shows until the arm has turned a long way,
and nothing fuzzy ever sticks out past his outline. Where the arm swings clear of his body
instead, its cut end gets an outline, kept underneath the arm so that it only shows
outside it. The side of the coat each arm hid is drawn in. The arm on our right is drawn
raised in a wave; turned down 80 degrees it hangs at his side, which is how he walks, sits
and sleeps.

**Hand.** The waving hand turns at the wrist, and the ragged end of his shirt cuff goes with
it. Under it the sleeve is closed off: its dark inside, and the rim of the opening.

**Boots.** Each boot is a layer behind the ragged end of its trouser leg, carried on upwards
out of sight. So a boot can be picked up, when more of it slides up into the trouser leg,
tipped, or dropped in a hop; and the rest of him can sink down over both, which is how he
sits.

**Lightning.** Each stroke is a straight line from the sky to a bolt, broken in the middle
and pushed sideways, five times over, with a couple of forks; it takes a new path every
frame. It is drawn white-hot inside a pale blue halo that deepens to blue at its edge, so it
shows on a light desktop as well as a dark one. While it is on him, every third frame he is
lit by it: all of him goes pale blue-white, the light parts most and the outlines least.

Every clip is drawn on the same canvas with the feet in the same place, then trimmed to
the part it uses, which keeps the pack quick to load. `character.json` records where the
feet are in each clip (`anchor`), so nothing jumps between clips.

| Clip | When the app shows it |
| --- | --- |
| `idle.webp` | Standing (the app adds the breathing). Blinks, a wave with a laugh, a tip of the head, and a spark at the bolt in his temple that gives him a start. |
| `walk.webp` | Wandering along the floor: one stride of a monster's lumber, rocking from boot to boot and picking each one up, arms hanging and swinging. The app adds no motion of its own to a walk clip. |
| `sit.webp` | Sat down in a heap with his boots sticking out from under him. Blinks, and a pleased moment. |
| `dance.webp` | During all 15 built-in dance moves, which add their own bounces, leans and spins, and which is when the app sends up its music notes. His waving arm punches up on each beat and the other swings out, his head rocks, and he laughs on one beat and grins on the next. Also listed as **Monster Bop**. |
| `dance_monster_mash.webp` | **Monster Mash**, under **Dance move**. Four beats at the default 120 BPM: two great stomps, one boot and then the other, with his arm held out stiff, then both arms up twice with a hop and a laugh. Clip dances get no motion from the app, so the stomps and hops are drawn in. |
| `dance_its_alive.webp` | **It's Alive!**, under **Dance move**. Eight beats. Sparks gather at his bolts and he looks worried; lightning comes down into both of them and he goes rigid, hair on end, lit up and shaking; it lets go and he stands there smoking, shakes his head and throws his arms up. |
| `action_lose_head.webp` | **Lose His Head**, under **Actions**, about four seconds. A spark at his neck and his head pops off, goes up, turns right over and comes down; he catches it on his neck with a thump, wobbles, and waves to show that all is well. |
| `drag.webp` | Being carried, and falling: wide eyes, a little "o", boots kicking and arms waving. |
| `sleep.png` | Asleep sitting up, head dropped to one side. The app adds the breathing and the Zs. |

## Changing things

Each clip is a short function near the end of `make_frames.py` (`idle`, `walk`, `sit`,
`sleep`, `bop`, `monster_mash`, `its_alive`, `dangle`, `lose_head`) that returns a list of
`(pose, milliseconds)`. A pose can set:

- `eyes`: a pair, each `"open"`, `"closed"`, `"happy"`, `"wide"`, or a number from 0 to 1
  for an eye part way shut
- `mouth`: `"smile"` (as drawn), `"open"`, `"o"`, `"line"` or `"zap"`
- `head`: degrees his head tips (positive is to our right); `head_dx`, `head_dy`: how far
  it moves, in pixels of `cutout.png` (negative `head_dy` is up); `head_turn`: degrees it
  has turned about its own middle, for when it is off; `behind`: `True` to draw his hand
  behind his head, not in front of it
- `hair`: 0 to 1, how far his hair stands on end
- `arm_l`: degrees the arm on our left is raised from where it hangs
- `arm_r`: degrees the waving arm is raised from where it is drawn; about -80 hangs it at
  his side. `hand`: degrees the hand turns at the wrist (positive is outwards)
- `lift`: a pair, how far each boot is raised, in pixels; `tip`: a pair, degrees each boot
  is tipped; `spread`: how far apart the boots are moved, in pixels
- `crouch`: 0 to 1, how far he has sunk over his boots; at 1 he is sitting
- `lean` (degrees, positive tips the whole of him right), `squash` (positive is shorter
  and wider), `dx`, `dy` (pixels; negative `dy` is up)
- `flash`: 0 to 1, how brightly he is lit by lightning
- `fx`: a list of `("sparkles", [(x, y, size, angle), ...])`,
  `("lightning", [(from, to, seed, width), ...])` and
  `("smoke", [(x, y, radius, opacity), ...])`, in canvas pixels. `rig.place(point, part,
  **pose)` says where a point of the drawing has got to in a pose.

To add a dance, write another function and add a line to `CLIPS`; any key starting with
`dance_` appears under **Dance move**, and any starting with `action_` under **Actions**.
An action should start and end standing as in the idle clip.

To move a cut, change its list of points near the top of `make_frames.py`; they are pixels
of `cutout.png`.
