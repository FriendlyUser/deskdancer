# How Biscuit was made

Biscuit is a corgi puppy: a round ginger head with a white blaze down the middle, huge glossy
brown eyes, a black button nose and its tongue hanging out, two enormous ears with pink
insides, a lick of hair on top, a white ruff of fur on its chest, white socks with pink pads,
and a bushy tail with a white tip. In its picture it sits, looking a little to the left.

Biscuit is an original character, made for the author's apps. Its look is a picture that the
project's author made with an AI image generator: `reference.webp` in this folder. Biscuit is
a cut-out puppet of that picture. `make_frames.py`
takes the picture off its white paper, cuts it into parts, paints in what each part covered,
and then builds every frame of every clip by moving, turning and bending those parts, with the
tools in `puppet_art.py`. Sitting still (the first frame of the idle clip) Biscuit is the
picture itself. What the picture does not have is painted by the script, in colours taken from
the picture: eyelids, a chin with no mouth in it (for a shut mouth), the belly behind its front
legs, the hind legs it stands on to walk, and the things in its clips (a biscuit, crumbs,
hearts, stars, dust, streaks of speed, a bark).

The app never reads this folder (its name starts with `_`); it is here so the animations can
be changed and rebuilt.

| File | What it is |
| --- | --- |
| `reference.webp` | The picture Biscuit is made from (1077 x 992, on white paper). |
| `make_frames.py` | Cuts the picture up, and builds every clip and `character.json`. |
| `puppet_art.py` | The puppet tools: masks to cut a picture into parts, painting in what a part hid, and parts that move, turn and bend. |
| `chibi_art.py` | The drawing tools for the things painted from shapes, and what turns a clip into frames and saves the pack and the picture for the README. |

Biscuit was first made for the author's other app, Buddy Studio Desktop, and the script and
its two modules come from there. Only the last step differs here: each clip is saved as one
animated WebP file with its frame timings inside it, as DeskDancer's other packs are, where
that app has sprite sheets. Two clips were also drawn in a little, to fit in the mate's window
(see "The mate's window" below). Otherwise it looks and moves as it does there.

**Biscuit looks to the left.** Every other character's artwork faces right. Biscuit's pack says
`"facing": "left"` in `character.json` (the script passes `facing="left"` to
`chibi_art.build_pack`), and the app mirrors its frames when it faces right, which is how a
mate stands until it has walked somewhere. So in this script "forward" is to the left: its
walk is a trot to the left.

## Rebuilding the animations

```bash
pip install numpy pillow
python3 make_frames.py
```

It takes about a minute and overwrites the clips and `character.json` in the folder above.
Then right-click the mate and choose **Character > Reload characters**. Running it twice
gives the same files.

```bash
python3 make_frames.py dance_zoomies walk     # rebuilds only the clips named
python3 make_frames.py --showcase             # draws docs/biscuit.png, its picture in the README
python3 make_frames.py --check                # is Biscuit sitting still the picture? (numbers)
python3 make_frames.py --parts /tmp/biscuit   # saves every cut-out part there, to look at
python3 make_frames.py --sheet                # also saves sheet.png: ten frames of every clip built
```

## From the picture to a puppet

Everything in the script is measured in the picture's own pixels ("units"), from its top-left
corner. Frames are saved at about a quarter of that size (`DENSITY`), so a frame is the picture
made smaller, not redrawn.

**Off its paper.** This is the hard part of this picture: the paper is white, and so are
Biscuit's cheeks, chest, paws and the tip of its tail, with only a faint cream line round them;
the picture also has a pale glow round it, and in places a second faint line a little way off
the figure. Two tests are used together (`figure_alpha`). Where Biscuit is strongly coloured,
the colour itself says where it ends. Where white fur meets the paper, a flood of "nearly
white" from the border of the picture says so, stopping at the faint line; those places are
marked by hand, as polygons (`FUR`), because nothing in the picture tells them from the glow.
The top of the white blaze, where even that line fades out, is given as a line (`BLAZE_TOP`).
Along the edge each pixel is then made as see-through as it is close to white, measured
against the colour it runs up to, and the white is taken out of those pixels, so no pale rim is
left on a dark desktop.

**Into parts.** The paws and the front legs, which are white against orange, are found by
colour. The other cuts are polygons along the picture's dark lines, read off the picture and
listed in the script. Each part that lies on top of another takes the whole of its own outline
with it, and the part beneath is carried on under it, so that nothing shows through when it
moves.

| Part | Turns about (units) | Painted in, where the picture hid it |
| --- | --- | --- |
| `head`: the head, with the face | the neck, (480, 610) | its top behind the lick of hair, with the line of it; the fur under each eye, each brow and the mouth |
| `mouth`: its open mouth and tongue | hinged along the muzzle, (476, 500) | (shut, only the chin shows) |
| `brow_l`, `brow_r`: the two dark marks over its eyes | their middles | |
| `tuft`: the lick of hair | where it grows from, (512, 152) | |
| `ear_l`, `ear_r` | where they join the head, (322, 232) and (736, 282) | each carried on behind the head |
| `torso`: the chest, the flank and the haunch | swells about its base, (500, 940) | the fur of the chest up under the chin; the haunch round behind the paw that lies against it |
| `tail` | where it joins the body, (816, 812) | its root, behind the haunch |
| `leg_l`, `leg_r`: the front legs | the shoulders, (396, 792) and (552, 792) | each carried on up under the fur of the chest; the right one's edge where the hind paw hides it |
| `foot_l`, `foot_r`: the hind paws it sits on | the heels | the left one a little way behind the front leg |
| `thigh`: the far thigh, between the left hind paw and the chest | with the body | under the paw in front of it |
| `belly`: what is behind the front legs | with the body | all of it but the dark gap between the legs |
| `hind_near`, `hind_far`: the hind legs it stands on | their soles | they are the front legs again (see below) |

The floor is at y = 952 (`FEET`); that point of every frame is the anchor in `character.json`.

**The face.** At rest the picture's face is not touched. For each eye there are four other
states: half shut, shut (a curve that hangs down, with two lashes), smiling (a curve that
arches up) and screwed up tight. Each is the fur of the face carried on over the eye (orange
above the line where the cheek begins, white below it), with a line drawn on it in the colour
of the eye's own outline. A blink goes half shut, shut, half shut; and whenever the eyes change
between open and shut, one frame with the lids half way is put between. The brows are parts of
their own, so that they can lift and tip (worried, pleading, surprised). The mouth is a part of
its own too, over a chin painted with no mouth in it: it is squeezed towards the line of the
muzzle to close (shut, that line is all there is) and drawn out longer for a yawn or a bark.

**Soft parts.** The ears bend over in their outer half, the lick of hair is swept one way or
the other, and the tail turns about its root and curls at its tip (`flopped`). Springs drive
them (`prepare`): the ears and the hair fly up when Biscuit drops and flop out when it lands,
and trail behind when it runs or tips its head; the tail trails and curls; the head sinks and
bobs on landing.

**Up on its legs, and lying down.** The picture shows Biscuit sitting. To walk, it gets up
(`stand`): its haunch is lifted a little, the two paws it sat on are left out, and it is given
two hind legs, which are its front legs over again, the near one in front of the haunch where
the paw was and the far one, smaller and in shade, behind the belly. To lie down (`down`), its
body is squashed to the floor and its head comes down over its front paws. A front leg moves
by leaning from its shoulder, which stays put under the fur of the chest, so its sole stays
flat on the floor; lifted, it shortens.

**Things.** The biscuit, the crumbs, the hearts, the stars, the dust, the streaks of speed, the
"!" and the bark are painted from shapes with the drawing tools in `chibi_art.py`, once
each, in the picture's colours and with its dark line, and put into frames as parts.

**Checks worth repeating after a change to the cutting.** The first frame of the idle clip,
drawn at the picture's full size, should be the picture: inside the figure no pixel differs by
more than a few levels of 255, and its edge is exactly as see-through as the figure's own
(`--check` prints the numbers). And frames should look clean on a white, a bright green and a
nearly black ground (`--parts` saves Biscuit sitting, standing and lying down on all three).

## The clips

| Clip | When the app shows it, and what is in it |
| --- | --- |
| `idle.webp` | About, at rest: sitting as in the picture. It breathes and pants, its tail wags, it blinks; it tips its head to one side with an ear cocked, drums its front paws on the floor for joy, tips its head the other way, and wriggles a hind paw. It begins and ends as the picture itself. |
| `walk.webp` | Wandering: up on all four legs, a trot to the left (the app turns it round for the other way). Each paw is still on the floor while it carries Biscuit over it; its tail is up and going. |
| `sit.webp` | Resting: lying down. It pants and looks about, yawns hugely, smacks its lips, rests its chin on its paws with its tail thumping, and lifts its head again. |
| `sleep.webp` | Asleep, chin on its paws, its ears gone soft, breathing slowly; an ear twitches, and a paw, as it dreams. The app adds the Zs. |
| `dance.webp` | During all the built-in dance moves, which add their own body motion: sat up, its front paws drumming, its tail going, a happy face. Listed as **Tippy Taps**. |
| `dance_zoomies.webp` | **Zoomies**, eight beats: a play bow, and off it tears to the left, turns on the spot (like a card), tears right across to the other side, turns again, and comes back to skid to a stop and sit, with streaks of speed and puffs of dust. |
| `dance_biscuit_time.webp` | **Biscuit Time**, eight beats: a biscuit is tossed in from the left; Biscuit spots it ("!"), watches it come, jumps and snaps it out of the air, munches it up with crumbs flying, gulps, and is delighted: hearts, its tongue out, its paws drumming. |
| `dance_good_dog.webp` | **Good Dog!**, sixteen beats: its tricks, one after another. It gives a paw and shakes; gets up, hops and spins round; lies down flat with its chin on its paws; speaks, twice; jumps as high as it can; and is told how good it is. |
| `drag.webp` | Being carried: it hangs there, stretched, its paws paddling, its ears and tail drooping, a worried face. |
| `fall.webp` | Dropping through the air: ears, tail and the lick of hair streaming up, legs out, mouth wide open. |

The app adds no motion of its own to a character's own dances, so the runs and jumps are in
the frames. At the usual 120 BPM the eight-beat dances last four seconds. All three are
dances, not actions: they are done to the beat, with the music notes and the glowing floor.

## The mate's window

Nothing the app draws can go outside the mate's window, which reaches from the feet as far to
each side as the idle clip is tall (about 965 units for Biscuit) and 1.8 times that upwards.
Two clips go somewhere: in Zoomies Biscuit runs 320 units each way (`DASH`) with streaks of
speed behind it, and in Biscuit Time the biscuit is thrown in from 850 units to the left. Both
are a little less than in the other app (370 and 960), where the streaks' ends and the first
two frames of the biscuit would have been cut off here. The script measures every clip when
it builds and says so if one no longer fits.

## Size and memory

The app keeps every frame of a clip it is showing unpacked in memory, and drops a clip that
has not been shown for a minute. With every clip loaded at once Biscuit would take about
120 MB; sitting about, with only its idle clip, about 20 MB. Its three own dances are saved
at 70% to 75% of the size (the last number of each line in `CLIPS`),
and `character.json` gives each a `scale` that draws it back up to full size.

The clips are saved as WebP with their colours a little lossy (`QUALITY`, 95 of 100) and how
see-through each pixel is exact. A painted picture does not pack well losslessly; like this
the pack is about 9 MB on disk, for a difference that cannot be seen at the size it is shown.

`TARGET_HEIGHT` is how tall Biscuit sitting still is on screen at 100%, in pixels (136, ears
and all); `character.json`'s `height` is worked out from it, and comes out a little larger
because the idle clip has a little hop in it.

## Changing things

Each clip is a function near the end of `make_frames.py` (`idle`, `walk`, `lying`, `asleep`,
`tippy_taps`, `zoomies`, `biscuit_time`, `good_dog`, `carried`, `falling`). It is given the
time in seconds and returns a pose: only what differs from `BASE`, which lists every setting
with a comment. The ones used most:

- `x`, `y`, `lean`, `squash`, `width`: the whole of it, in units and degrees (`width` -1 turns
  it round; passing through 0 is a card turn). `pivot` is what it leans about: its feet,
  unless given.
- `stand` (0 sitting, 1 up on its legs) and `down` (1 lying down).
- `breath`, `head`, `nod`: the body swollen with a breath; the head tipped about the neck, and
  sunk towards its paws.
- `eyes` (`"open"`, `"half"`, `"closed"`, `"happy"`, `"squint"`, or a pair, left eye first),
  `brow_l`, `brow_r` (moved across and down, and turned) and `mouth` (1 as in the picture, 0
  shut, up to about 1.5 for a yawn).
- `ear_l`, `ear_r`, `tuft`, `tail`, `curl`: added to what the springs give (positive ears flop
  outwards; a negative `tail` lifts it). `still` 1 stops the springs altogether.
- `leg_l`, `leg_r`: each front paw carried across (left is negative) and lifted, in units, and
  the leg turned about its shoulder, in degrees. `trot(u, reach)` gives all four legs for a
  moment of a trot.
- `foot_l`, `foot_r`: the hind paws it sits on, moved and turned; `hind_l`, `hind_r`: the hind
  paws it stands on.
- `behind`, `before`: other things to draw, each made with `put(part, x, y, turn, size, how
  solid)`, or a function that is given where Biscuit's parts are (the biscuit in its mouth
  uses that).

"Left" and "right" are as we look at the picture. Distances are in the picture's units: Biscuit
is 932 tall and 855 wide, tail and all, and the floor is at y = 952. The clip must end as it
began, because it loops. `CLIPS` gives each clip its menu name, length, frames a second and
pixel factor; to add a dance, write another function and add a line whose key starts with
`dance_`.

To change the cutting, change the polygons near the top of the script, and look at the result
with `--parts`. If the picture itself is replaced, every polygon and pivot has to be read off
the new one again, and so do the places where white fur meets the paper (`FUR`).

`WALK_SPEED` has to match how fast the app moves a walking mate (0.55 of the idle clip's
height a second); if the idle clip is made taller (a higher hop, say), the script says so when
it builds, and gives the number to set, or the paws would seem to slip.
