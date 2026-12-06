# How Munchlax was made

Munchlax is drawn by a script, like Piplup, but it is not drawn flat. The script holds a
model of it in three dimensions, made of a handful of solids, and for every frame it works
out what an eye standing in front of that model would see: a straight line is followed
from the eye through each pixel until it meets the model, and the pixel is painted by what
it met there and how the light falls on it. No picture is in the pack and none is read to
build it, so every frame of every clip is drawn fresh, which is why Munchlax can turn right
round, open its mouth, sit down and jump.

Its shape was not drawn by eye. It was fitted to four pictures of Munchlax, from the front,
the back, the side and three-quarters on: the model was drawn from each of those four
places and laid over its picture, and its numbers were changed a little at a time, by a
program, until the outlines and the cream and white parts inside them lay on top of each
other as nearly as they would, which is about 95 parts in 100 of the outline in each of the
four. What an outline cannot show (where an arm lies against the body, how big the feet
under the hem are, the fingers) was measured on the pictures and set by hand. Its colours,
and the way the light falls on it, were measured on the same pictures. The app never reads
this folder (its name starts with `_`); it is here so the animations can be changed and
rebuilt.

| File | What it is |
| --- | --- |
| `make_frames.py` | Draws Munchlax, and builds every animation and `character.json`. |

## Rebuilding the animations

```bash
pip install numpy pillow
python3 make_frames.py
```

It takes about ten minutes on four cores, and overwrites the clips and
`character.json` in the folder above. Then right-click the mate and choose **Character >
Reload characters**. `python3 make_frames.py --sheet` also saves `sheet.png` with frames of
every clip on one page, and `python3 make_frames.py dance_metronome walk` rebuilds only the
clips named. Running it twice gives the same files, byte for byte. To look at a change
quickly, `MUNCHLAX_SS=1 python3 make_frames.py walk` draws rougher edges several times
faster; build without it before keeping the result.

`python3 make_frames.py --turn` saves `turn.png`, the model standing seen from eight sides,
which is the quickest way to see what a change to its shape has done, and `python3
make_frames.py --showcase` draws `docs/munchlax.png`, its picture in the README.

## How it works

**Solids given by their cross-sections.** Most of it is made of one kind of solid: a part
has an axis, and at each place along the axis it is so wide, so deep in front of the axis
and so deep behind. Its head, its body, its ears and its arms are all made that way, each
from a short list of numbers near the top of the script. That is what lets the head be a
wide bun, flat underneath; the body a bell that is fuller in front, at the belly, than
behind; the ears fat and blunt; and the arms soft flippers, wider one way than the other.

**How far is the nearest surface?** What the drawing needs to know about the model is one
thing: for any point in the room, how far it is from the model's surface, and which part
that is. For a solid of the kind above this is looked up, not worked out. Measured in
"depths" instead of units, forwards and backwards, the solid is round, so how far a point
is from it depends only on how far along the axis the point is and how far out; that is
worked out once for every point of a fine grid, and kept. A line of sight is then followed
by stepping along it by as far as the nearest surface is, which can never overstep, until
it is on a surface. The frame is first gone over in blocks of pixels, to find the blocks
that show nothing and to give the rest a head start. Where two parts meet they are run
together a little, so an arm grows out of the shoulder and an ear out of the head with no
seam.

**Head and mouth.** The head is one such solid, cut in two all the way round by the line of
its mouth: what is above the cut is teal and what is below it, the jaw, is a dusky cream,
round the back of its head as well. With its mouth shut the two halves are one solid and
the line is only painted on, dark at the front and no more than a change of colour at the
back. To open it, the two halves turn apart about a line across the middle of the head,
from side to side: the jaw drops, the top of the head tips back a little, the corners of
the mouth are at the sides of the head, and behind them it stays whole. Between the halves
are the roof and floor of its mouth and a tongue lying on the jaw. Its two teeth are flat
points that stand on its jaw, against the lip above, cut off where they meet the line.

**Eyes.** They are painted on the front of the head, which is why they go round with it and
narrow as it turns away: a white oval that leans, a dark line round it, and a small dark
pupil towards the nose, which can look about and change size. Lids are fur, the same as the
fur round the eye, drawn over it from above (a blink, a sleepy look) or from below (a
smile), with one dark line along the lid's edge. An eye shut from above is a curve that
sags, and one shut from below an arch.

**Ears.** Two blunt bullets standing on its head, nearly touching at their roots. Each can
swing outwards and backwards. The cream spot on its head lies in the saddle between them,
and shows from behind as well.

**Body and hem.** The body is a bell, hidden at the top by the head. Towards its lower edge
it flares, and the edge is cut into 23 points, not all of one length, which is its hem;
underneath, it is hollow.
The patch on its belly is a round of cream with a soft edge. When it crouches, or sits, it
is the lower half of its body that squashes: its hem stays where it is and the rest of it
comes down.

**Arms and paws.** Each arm is a soft flipper, oval across and wider from front to back
than it is thick, which hangs from the shoulder a little out and forwards with its outer
side turned partly to the front. It ends in a paw: four short flat points side by side,
which are its fingers, and a thumb, one more such point, that lies along its front edge. An arm turns at the shoulder (out sideways, forwards,
across its front and about its own length) and bends at the elbow.

**Feet.** Each is the top half of an egg, flat on the floor, with three claws that point
down at the floor in front of it. Standing, nearly all of a foot is under the hem: a claw
or two show in the notches between the points, and the heels show from behind. They show
when it walks, when it is carried, and when it sits, with its feet out in front and their
soles towards us.

**Where we look from.** The four pictures were taken from close to and a little above: rings
that are level on the model, the line of its mouth and its hem, bow downwards in them, the
hem a great deal. So the eye here is in the same place, nearly one and a half times its
height in front of it, and what is nearer is seen larger. A more distant eye was tried and
fitted the pictures worse.

**Standing on the floor.** Seen from a little above, the lowest thing in the picture is not
its feet but the front of its hem, so that is where the pack's anchor is, which the app
puts on the floor of the desktop. Whenever it bows or rocks, the front of its hem would dip
below that line or lift off it. So, after a clip has been worked out, each pose is stood on
the floor (`stand`): its body rides up or down over its feet by as much as keeps the lowest
point of its hem on the line, and when its feet are stuck out in front of it, as when it
sits, the whole of it is lifted until its heels are on the line instead. A hop is on top of
that. The flat things a clip has placed on it, a bubble at its mouth, go with it.

**Light.** There are no lines and no hard edge between light and shade. The light comes
from up and to the right of us and a little in front, and it is fixed to the picture, not
to Munchlax, as it is in the pictures it was fitted to: when it turns round, the light
stays where it was. A surface comes into the light gradually as it turns to it, and goes
from its shade colour, which is bluer as well as darker, to its lit one; cream goes
through a third colour on the way. A place that is shut in, in a crease or under its
chin, goes to its shade colour too, and so does one in the shadow of another part. For the
shadows a second line is followed, from each point towards the light. Then a warm light is
laid over its edges: strongly over those that face upwards, as along the top of its head,
and less over those that face sideways; a dim one over those on its upper left; and its
very edge is darkened a little. Everything is drawn at three times the saved size and
averaged down, which is where the smooth edges come from.

**What trails after it.** Its ears, its arms and the hem of its fur are weights on springs.
After a clip has been worked out, the script goes through it and finds how its head, its
shoulders and its hips are speeding up at each moment: the ears trail behind a nod or a
jerk of the head and splay when it lands, the arms float up as it drops and flop when it
lands, and the hem swings. In a clip that repeats, the springs are run round it three times, so
the end meets the beginning.

**Things.** The apple is a solid like the rest of it, lit the same way, and so are the bowl
of Berry Bowl and what is in it: Aguav Berries, Chesto Berries and Poké Blocks, lying on a
low heap. The stars, the glow, the bubble, the dust, the rays a smack throws off and the
smell on the air are painted flat on the finished frame, in front of it or behind.

## The clips

| Clip | When the app shows it |
| --- | --- |
| `idle.webp` | Standing, turned a little to one side. It blinks; something catches its eye, and its eyes go there first and its head follows; its tummy rumbles, and it looks down and gives it a pat; it has a great yawn, arms out, smacks its lips and shifts its weight from one foot to the other. The app starts the clip again each time the mate comes back to standing, so the quiet things come first and the yawn is a treat. The app adds the breathing. |
| `walk.webp` | Wandering: one stride of a waddle, turned to go. It gives as each foot comes down, its body rocks over the foot that is down, its head stays more upright than the rest of it, and each arm swings against the foot on its own side. A foot on the floor goes back exactly as fast as the app moves the mate forward, so it does not slide: the nearer foot looks larger than the farther one, so it takes shorter strides in the room to cover the same ground in the picture. |
| `sit.webp` | Sat down, its feet out in front, resting on their heels with their soles towards us. It blinks, wiggles its toes, looks about, and gives a contented sigh. |
| `sleep.webp` | Asleep sitting up, slumped, its head sunk to one side and its ears gone soft, with a bubble at the corner of its mouth that grows as it breathes out. An ear twitches. The app adds the breathing and the Zs. |
| `dance.webp` | During all 15 built-in dance moves, which add their own body motion: it dips on each beat and turns its shoulders one way and then the other, arms flapping, beaming on one beat and looking about on the next. Also listed as **Tummy Bop**. |
| `dance_belly_drum.webp` | **Belly Drum**, eight beats: it drums on its belly, one hand and then the other, the belly wobbling from each smack; the drumming doubles into a roll; then both hands come down at once, it crouches, and jumps for joy in a burst of stars, and lands in a puff of dust. |
| `dance_metronome.webp` | **Metronome**, eight beats: both arms up, and the whole of it rocks from side to side, tick, tock, a foot coming off the floor each time and the hem of its fur trailing behind, while a light gathers at each hand; then it spins right round with a hop and the light goes off in a ring of stars. |
| `dance_apple_toss.webp` | **Apple Toss**, eight beats: it brings an apple out from behind its back, tosses it from hand to hand over its head, its head and eyes following it all the way, then throws it high, tips its head back with its mouth as wide as it goes, and catches it as it comes down in front of its face: a chomp, a munch, crumbs, and a gulp. |
| `action_nod_off.webp` | **Nod Off**, an action, played once through in seven and a half seconds: it yawns, its eyelids sink, its head nods lower each time, and it is asleep on its feet, tipping slowly over with a bubble growing at its mouth. The bubble bursts; it starts awake with a hop, shakes its head with its eyes screwed shut, and grins. |
| `action_berry_bowl.webp` | **Berry Bowl**, an action, played once through in twenty-one and a half seconds. A light gathers in the air beside it and a bowl heaped with berries and Poké Blocks pops out of it, riding on a little cloud. It jumps, and stares; the smell reaches it, and it shuts its eyes, puts its nose up and sniffs, turning to the bowl. It creeps up to it on tiptoe, nose first and paws out, in six steps. It gasps, takes the bowl in its paws and breathes it in twice. It eats an Aguav Berry from its paw, then a Poké Block; it tosses a Chesto Berry up and catches it in its mouth, head back. Then it has the rest with its face in the bowl, crumbs flying. It comes up with its cheeks full, chews and swallows, and looks into the empty bowl, which pops away again. It pats its belly, sighs, and burps. |
| `drag.webp` | Being carried: it hangs there, swinging a little, eyes wide and its mouth open, arms out, its feet hanging down below its hem and paddling up and down in turn. |
| `fall.webp` | Dropping through the air: arms flung up and fluttering, mouth wide open, ears streaming back, feet kicking. |

Clip dances get no motion from the app, so the hops, the jump and the spin are drawn in.
Each starts and ends standing as the idle clip begins, and so do the actions, whose last
frame is that very pose.

Berry Bowl is the one clip that takes the mate somewhere: nearly half its height, towards
the bowl. The creeping is drawn on the spot, and `character.json` says how far it has got at
each moment (`travel`), which is how far the app moves the mate. The bowl hangs in the air
where it appeared, so until it is in Munchlax's paws it is drawn coming the other way by as
much. Where the screen has no room on that side, the app plays the whole action the other
way round. At the usual 120 BPM the three dances loop in four seconds and
Tummy Bop in one.

The app keeps every frame of a clip it is showing unpacked in memory. `make_frames.py`
prints the total when it finishes: about 194 MB for every clip but the action at once,
but standing about, Munchlax holds only its idle clip, 28 MB, and each of the others is
read when it is needed and dropped a minute after it was last shown. The actions are never
unpacked at all: the app reads their frames from the file as it shows them. A frame is held
for as long as nothing has moved, and each clip is cropped to what it uses. The walk and
falling are drawn at 25 frames a second, the dances, the action and being carried at 20,
standing and sitting at 12 and the nap at 10. Frames are saved at one pixel to a unit
(`OUT`), which makes Munchlax about 300 pixels tall in them, twice the size the mate is
usually shown. On disk the pack is about 6 MB: the colours are saved a little lossy
(`QUALITY`, 94 of 100), and how see-through each pixel is, is kept exact.

## Changing things

Each clip is a short function near the end of `make_frames.py` (`idle`, `walk`, `sit`,
`sleep`, `bop`, `belly_drum`, `metronome`, `apple_toss`, `nod_off`, `berry_bowl`, `dangle`,
`falling`).
It is given the time in seconds and returns a pose: only what differs from `BASE`, which
lists every setting with a note beside it. A pose can set:

- `yaw`: which way it faces, in degrees: 0 is straight at us, 90 is side on, facing right
  (360 is once round). `x`, `y`, `z`: where it is, in units; `y` is a hop, up off the floor
- `lean`, `tip`: the whole of it leant over and tipped forwards about a point `pivot` high;
  `squash`: shorter and wider (positive), or taller and thinner
- `sway`, `bow`, `twist`: what is above its feet leant to its own left, bowed forwards, and
  turned on its hips; `rock`: leant to our right as we see it, whichever way it faces
- `crouch`: sunk down over its feet, in units: the lower half of its body squashes and its
  hem stays where it is (`sitting()` is the pose with it sat right down); `breath`,
  `plump`: its body swollen with a breath, and squashed out fat
- `head_yaw`, `head_nod`, `head_tilt`: its head turned to our right of its body, nodded
  down, tipped to our right; `head_squash`: positive is shorter and wider
- `mouth`: 0 is shut, 1 as wide as it goes
- `eyes`: a pair, one for each eye, each itself a pair: how far the upper lid is down and
  how far the lower lid is up, 0 to 1. `OPEN`, `SHUT` and `HAPPY` are ready made,
  `lids(upper, lower)` gives both eyes the same, and `blink(t, ...)` gives the upper lids
  for blinks at the times listed. `look`: where its pupils have gone to, in units right and
  up (about 5 is as far as they go); `pupil`: how large they are
- `ears`: a pair, each ear swung outwards and backwards, in degrees, added to what the
  springs give; `still`, which is not in `BASE`: 1 stops the springs altogether
- `arm_l`, `arm_r`: each made with `arm(raised, forward, across, bent, rolled)`, in
  degrees: raised out sideways, swung forwards, brought across its front, bent at the
  elbow, and rolled about its own length. `REST` is an arm hanging. `reach(side, point)`
  finds how to hold an arm so that its paw is at a point, and `on_belly(side)` and
  `HOLDING` are ready made
- `foot_l`, `foot_r`: each foot moved out, up and forwards, in units; its toes tipped up,
  and turned outwards, in degrees
- `hem`: the hem of its fur swung to its left and forwards, added to what the springs give
- `things`: solid things beside it, each `(what, where, how big, turned, rolled)`, with
  where it is in the room. They are `apple`, `bowl`, `heap` (what the bowl is heaped with),
  `aguav`, `chesto`, `block_pink`, `block_blue` and `block_gold`. A sixth value, `True`,
  says that it holds the thing, which then goes with it when the pose is stood on the floor
- `fx`: flat things painted over it, each `(name, x, y, options)`, with where it is on the
  frame, in units across and up from the anchor. The names are `star`, `glow`, `bubble`,
  `pop`, `dust`, `pom`, `crumb` and `whiff` (a smell on the air); the options are `size`,
  `alpha`, `back` to put it behind Munchlax, `rot` (degrees) for `star`, `pom`, `crumb` and
  `whiff`, `tint` for a `crumb` of one of the things in the bowl, and `fixed` for something
  that belongs to the room and must stay where it is put when the pose is stood. The function
  `where(pose, part, point)` says where a point of one of its parts is in a pose, in the
  room and on the frame, before the pose is stood on the floor; what is placed by it is
  moved with the pose when it is stood
- `flash`: 0 to 1, how far the whole of it is lit to white

Distances are in units: standing, Munchlax is about 275 tall to the tips of its ears (and
about 300 on the frame, where flat things are placed, because the eye is close), and y = 0
is the floor.
"Left" and "right" are as we see them when it faces us. `CLIPS` lists each clip's file, its
name in the menu, its length, how many frames a second to sample it at, whether it repeats,
and whether it stands on the floor (being carried and falling do not). A clip that loops
must end as it began. To add a dance, write another function and add a line to `CLIPS`; a
key starting with `dance_` appears under **Dance move**, and one starting with `action_`
under **Actions**. An action that takes the mate somewhere also has a line in `TRAVEL`:
the function that says how far it has got by each moment, and when it starts and stops.

`HEIGHT` is how tall it stands on screen at 100%, in pixels. `height` in `character.json`
is worked out from it, and comes out a little larger, because the app makes the whole idle
clip that tall, and the clip is at its tallest when Munchlax looks down at its tummy: its
ears tip towards us and are seen higher. If the idle clip is changed so that it
comes out taller or shorter, the script says so when it builds and gives the number to set
`IDLE_TALL` to: the walk's stride is worked out from it, since the app moves a walking
mate 0.55 of the idle clip's height a second. The script also measures every clip it
builds against what the app will show of it (the mate's window, and the smaller box that
Windows cuts a resting mate down to) and says so if one reaches outside.

The sizes of its parts, the colours and the light are the constants at the top of the
script, each with a note beside it.
