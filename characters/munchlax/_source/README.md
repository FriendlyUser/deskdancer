# How Munchlax was made

Munchlax started as one picture, supplied by the owner of this project: a round blue
creature covered in fur, with two tall pointed ears, big white eyes, a cream jaw with two
teeth sticking up out of it, a cream patch on its belly, stubby arms, a ragged hem of fur
and clawed cream feet. It is a cut-out puppet of that picture. `make_frames.py` cuts the
picture into parts, paints in what each part hid, and builds every frame of every clip by
moving, turning and bending those parts. Standing still (the first frame of the idle clip)
it is the picture itself. What the picture does not have is painted by the script, in
colours taken from the picture: the inside of its mouth, its eyelids, the sides of its body
under its arms, the tops of its feet, the soles of its feet, and the things in its clips
(an apple, stars, a glow, dust, a bubble).

The app never reads this folder (its name starts with `_`); it is here so the animations
can be changed and rebuilt.

| File | What it is |
| --- | --- |
| `original.jpg` | The picture as received (765 x 1024), on black, with a ring of light on the floor. |
| `cut_out.py` | Takes it off the black background, and the light on the floor with it, and saves `cutout.png`. |
| `cutout.png` | The result, the same size as the original, on a transparent background. |
| `make_frames.py` | Builds every animation and `character.json` from `cutout.png`. |

## Rebuilding

To change the animations, only the last step is needed:

```bash
pip install numpy pillow opencv-python-headless
python3 make_frames.py
```

It takes two or three minutes and overwrites the clips and `character.json` in the folder
above. Then right-click the mate and choose **Character > Reload characters**. Running it
twice gives the same frames.

```bash
python3 make_frames.py idle dance_metronome   # rebuilds only the clips named
python3 make_frames.py --sheet                # also saves sheet.png: frames of every clip built
python3 make_frames.py --parts                # saves parts.png: the puppet's pieces pulled apart, and the things
python3 make_frames.py --check                # is it, standing still, the picture? (numbers)
python3 make_frames.py --showcase             # draws docs/munchlax.png, its picture in the README
```

To redo `cutout.png` from the original as well:

```bash
python3 cut_out.py original.jpg cutout.png
```

The picture is big enough as it is (it is 850 pixels tall in it), so it is not enlarged
first.

## How it works

**Cut-out.** The picture is a render on black, so no model is needed. The black is filled
in from the border of the picture through everything dark; dark places inside the figure
are not reached and stay. On the floor round its feet the picture has a ring of grey light.
It is grey and nothing of the figure is, so near the floor the fill also runs through
anything dim with no colour in it. Along the edge, each pixel is part figure and part
black, and on black the picture is the figure's colour times how much of the pixel it
covers: so the cover is how bright the pixel is against the fur just inside it, and
dividing by it gives the colour back. That keeps the fuzz of the fur and leaves no dark rim
on a light desktop.

**Head.** Everything above the bottom of its cream jaw is one layer: ears, face and jaw.
It tips and nods about a point on its neck. The cut runs along the dark line where the jaw
lies on the body, and the top of the body is carried on up under it, darker the further
under it goes, for when the head lifts.

**Mouth.** In the picture its mouth is shut: it is the line where blue fur meets the cream
jaw, which the script reads off the picture. To open it, the fur above the line is pushed
up and the jaw below it is pressed down towards its lower edge, both most in the middle of
its face and not at all at the corners, and the inside of the mouth is painted in between:
deep red, darker under the upper lip, with a tongue lying on the jaw. Opened wide, the
whole top of its head goes up with the lip, eyes and ears and all, which is how a mouth
that size opens. A small mouth (`mouth_w` under 1) only moves the fur just above it. Its
two teeth are lifted off the fur (which is painted in behind them) and stand on the jaw,
so they go down with it. Something can be put in its mouth: it is drawn in front of the
tongue and behind the lips and teeth.

**Eyes.** Each eye is found by its colour, lifted off with the dark rim round it, and the
fur carried on underneath. The pupil is taken off the white by how much darker than the
white the picture is there, so it can be moved about on the white, and made larger or
smaller, without a patch showing. Lids are that fur again, a little darker, with a dark
edge: the upper one comes down in a curve that starts as the top of the eye and ends as the
bottom of it, which is a blink, a sleepy look or an eye shut; the lower one comes up the
other way, which is a smile.

**Ears.** They bend sideways above where they join the head, more the higher up, each on
its own.

**Arms.** Each arm is cut off along the crease where it lies against the body, and turns
about the middle of that cut, its shoulder. The picture does not show the body under the
arms, so each side of it is drawn in: a line for where the side runs, and fur painted in
from there as far in as the arm's shadow reached, with its colours blended from the fur
beside it and its grain taken from fur a little way off. While an arm is where the picture
has it, a strip of the body beside it goes with it, so that standing still nothing has
changed. Where a raised arm lies on the body its cut end is faded out, so it comes out of
the fur instead of ending in an edge. An arm can also be swung across its front (`reach`):
it is turned over like a card about its shoulder, which is what an arm coming towards you
looks like, and throws a soft shadow on the fur behind it.

**Feet.** Each foot is found by its colour under the hem of the fur and is a layer behind
it. What the fur hid of it is painted in from what shows, darker the further up it goes,
so a foot can be picked up, tipped, or let hang down when it is carried. Sitting, its feet
are out in front of it with their soles towards us: the soles, and the claws standing up
behind them, are painted from shapes in the feet's own colours.

**Body.** Lean, squash and hops are all about the point between its feet. Its belly can be
pushed in or out round its middle, for a smack on it or a gulp, and the hem of its fur
swings sideways, more the lower it hangs.

**What trails after it.** Its ears and the hem of its fur are weights on springs. After a
clip has been worked out, the script goes through it and finds how its head and its body
are speeding up at each moment; the ears bend back from that and splay when it lands, and
the hem swings. In a clip that repeats, the springs are run round it three times, so the
end meets the beginning.

**Things.** The apple, the stars, the glow, the dust, the bubble and the rays a smack
throws off are painted from shapes, once each, lit from the upper left like the picture,
with no line round them.

Every clip is drawn on the same canvas with the feet in the same place, then trimmed to
the part it uses. `character.json` records where the feet are in each clip (`anchor`), so
nothing jumps between clips.

## The clips

| Clip | When the app shows it, and what is in it |
| --- | --- |
| `idle.webp` | Standing (the app adds the breathing). It blinks, looks one way and then the other, and flicks an ear. Its tummy rumbles: it looks down at it, gives it a pat, and is pleased. And it has a great yawn, eyes screwed shut and arms out, and smacks its lips after. It begins as the picture itself. |
| `walk.webp` | Wandering along the floor: one stride of a waddle, tipping from foot to foot and picking each one up, arms out for balance, its ears and its fur swinging. The app adds no motion of its own to a walk clip. |
| `sit.webp` | Sat down with its feet out in front, soles towards us. It blinks, wiggles its toes, looks about, and gives a contented sigh. |
| `sleep.webp` | Asleep sitting up, its head sunk and its ears gone soft, breathing slowly, with a bubble at the corner of its mouth that grows as it breathes out. The app adds the Zs. |
| `dance.webp` | During all 15 built-in dance moves, which add their own bounces, leans and spins, and which is when the app sends up its music notes. Its arms pump on each beat, its head rocks and its belly bounces; it beams on one beat and looks about on the next. Also listed as **Tummy Bop**. |
| `dance_belly_drum.webp` | **Belly Drum**, eight beats. It drums on its belly, one hand and then the other, the belly bouncing back from each smack; the drumming doubles into a roll; then both hands come down at once and it jumps for joy in a burst of stars, and lands in a puff of dust. |
| `dance_metronome.webp` | **Metronome**, eight beats. Both arms up, wagging from side to side, tick, tock, its head and eyes going with them, while a light gathers at each hand; then the light goes off in a flash and a ring of stars over its head. |
| `dance_apple_toss.webp` | **Apple Toss**, eight beats. It takes an apple out from under its fur, tosses it from hand to hand over its head, watching it all the way, then throws it high, opens its mouth as wide as it goes and catches it: a munch, crumbs, a gulp that shows in its belly. |
| `action_nod_off.webp` | **Nod Off**, under **Actions**, seven seconds. It yawns, its eyelids sink, its head nods lower each time, and it is asleep on its feet, tipping slowly over with a bubble growing at its mouth. The bubble bursts; it starts awake with a hop, shakes its head, and grins. |
| `drag.webp` | Being carried: it hangs there stretched, eyes wide and its mouth a little "o", arms waving, feet paddling. |
| `fall.webp` | Dropping through the air: arms flung up, mouth wide open, ears and fur streaming, feet kicking. |

The app adds no motion of its own to a character's own dances or to an action, so the hops
and jumps are in the frames. At the usual 120 BPM the eight-beat dances last four seconds.

## Size and memory

Frames are saved at just under half the picture's size (`OUT`), which is about as large as
the mate is ever drawn. The app keeps every frame of a clip it is showing unpacked in
memory, and drops a clip that has not been shown for a minute; the script prints what each
clip comes to. Standing about, with only its idle clip, Munchlax takes about 63 MB, and the
largest of its dances about 87 MB while it is being danced. Moments of a clip that are the
same are saved as one frame held for longer, which is why the idle clip, most of which is
standing still, is 94 frames and not 170.

The clips are saved as WebP with their colours a little lossy (`QUALITY`, 92 of 100) and
how see-through each pixel is exact.

`HEIGHT` is how tall it stands on screen at 100%, in pixels (150, ears and all).
`character.json`'s `height` is worked out from it, and comes out a little larger because
the app draws the whole idle clip that tall, and in its yawn it stretches.

Nothing the app draws can go outside the mate's window, which reaches one of the idle
clip's heights to each side of the feet and 1.8 of them above. The script measures every
clip when it builds and says so if one no longer fits, or if something has gone off the
edge of the canvas it draws on.

## Changing things

Each clip is a function near the end of `make_frames.py` (`idle`, `walk`, `sit`, `sleep`,
`bop`, `belly_drum`, `metronome`, `apple_toss`, `nod_off`, `dangle`, `falling`). It is given
the time in seconds and returns a pose: only what differs from standing still as in the
picture. `CLIPS` gives each clip its file, menu name, length, frames a second and whether
it repeats. A pose can set:

- `eyes`: a pair, one for each eye, each itself a pair: how far the upper lid is down and
  how far the lower lid is up, 0 to 1. `OPEN`, `SHUT` and `HAPPY` are ready made, and
  `lids(upper, lower)` gives both eyes the same. `blink(t, ...)` gives the upper lids for
  blinks at the times listed.
- `look`: how far its pupils have moved, in pixels of `cutout.png` (about 8 each way is as
  far as they go); `pupil`: how large they are (1 as drawn).
- `mouth`: 0 shut, 1 as wide as it goes; `mouth_w`: how wide the opening is across its
  face (1 all the way; 0.35 is a small "o"). `in_mouth`: things to draw inside it.
- `ears`: a pair, how far each ear's tip is bent sideways, in pixels, added to what the
  springs give. `still`: 1 stops the springs altogether.
- `head`: degrees its head tips (positive is to our right); `head_dx`, `head_dy`: how far it
  moves (negative `head_dy` is up); `head_squash`: positive is shorter and wider.
- `arm`: a pair, degrees each arm is raised from where it hangs; over about 105 it goes
  behind its head. `reach`: a pair, 1 at its side and -1 swung right across its front;
  `stretch`: a pair, how long each arm is. `front`: a pair, `True` to draw that arm in
  front of its head.
- `lift`: a pair, how far each foot is raised, in pixels (negative lets it hang down);
  `tip`: a pair, degrees each foot is tipped; `spread`: how far apart they are moved.
- `crouch`: 0 to 1, how far it has sunk over its feet; `sit`: 1 shows the soles of its feet
  in place of the feet it stands on; `soles`: a pair, degrees each sole is turned.
- `lean` (degrees, positive tips the whole of it right), `squash` (positive is shorter and
  wider), `dx`, `dy` (pixels; negative `dy` is up).
- `belly`: positive pushes its belly in, negative swells it; `hem`: how far the hem of its
  fur is swung sideways, added to what the springs give.
- `flash`: 0 to 1, how far the whole of it is lit to white.
- `fx`: a list of `(name, x, y, options)` for things to draw, in canvas pixels. The names
  are `apple` (and `apple1` to `apple3`, with bites out of it), `star`, `glow`, `dust`,
  `bubble`, `pom`, `crumb` and `heart`; the options are `scale`, `rot` (degrees), `alpha`,
  and `back` to put it behind Munchlax. `rig.place(point, part, **pose)` says where a
  point of the picture has got to in a pose, going with its `"head"`, its `"body"` or an
  arm (`"arm_l"`, `"arm_r"`).

"Left" and "right" are as we look at the picture. A clip that repeats must end as it began.
To add a dance, write another function and add a line to `CLIPS`; any key starting with
`dance_` appears under **Dance move**, and any starting with `action_` under **Actions**.
An action should start standing as in the idle clip; its last frame is made to be exactly
that.

To move a cut, change its list of points near the top of `make_frames.py`; they are pixels
of `cutout.png`. `--parts` shows the result, and `--check` says how far standing still is
from the picture: a few hundred pixels along the cuts and round the feet differ, and
nothing else should.
