# Capturing a video of the game

Two scripts make a short video of the game at a constant frame rate (`FPS` in `capture.py`): `capture.py` records
takes as frames, and `assemble.py` cuts them into one video. They need [uv](https://docs.astral.sh/uv/), ffmpeg with
libx265 and libx264, and what `run_e2e.py` needs to bring up a stack. They were made under WSL2 with a GPU: the
browsers are launched to draw WebGL on it there (`--use-angle=gl-egl`, `GALLIUM_DRIVER=d3d12`). The take prints the
renderer WebGL got, and stops when it is SwiftShader, Chromium's software renderer, which is many times slower.

```bash
uv run tools/video/capture.py                    # the two takes into video-frames/
uv run tools/video/assemble.py ~/coop.mp4 --fade 15 'player:0:560#Every ship in port is another player' \
  '~player+partner:560:1240#Melina waits at the Agora, and Ariadne joins her' \
  '~player:1337:1800#Melina points at a hex and pings it before she acts' \
  '~player+partner:2560:2960#Each player plays their own hero' '~player:11186:11725' '~title:150'
```

## How it records

A screen recording drops and repeats frames whenever drawing a frame takes longer than a frame's time. `capture.py`
instead takes over the pages' clocks: headless Chromium runs with begin-frame control and virtual time, and the script
advances each page's clock by exactly one frame's time, has the page draw one frame on the GPU, saves it, and repeats.
Timers, animation frames, CSS animations and the board all follow that clock, so every saved frame is one frame's time
after the one before, however long it took to make.

The take has two players, each in a browser of their own: one GPU process refuses to draw a frame for one page while
it draws another's. One clock steps both pages together, so frame N of one take is the same moment as frame N of the
other, and the two can be cut side by side.

The pages are drawn at more device pixels than the video has (`SCALE`), which leaves `assemble.py` room to frame
part of the screen zoomed in with a pixel for every pixel of the video. Recording a take is far slower than real
time.

The mouse is real: the script sends mouse events through the browser, so hovers raise cards and mark hexes as they do
for a player, and an Alt-click pings a hex for the partner. Headless Chromium draws no pointer, so the script draws
one, with a ring on each press.

## The take

`capture.py` builds the bot client, starts this checkout's stack with `python3 run_e2e.py --no-test --plain-server`,
starts bots on it with `serve.py`'s `start_bots`, and stops both at the end. Starting it replaces a stack this
checkout's `run_e2e.py --serve` or `serve.py` left running: to keep yours, pass `--url` (below).

It opens the game twice, as two new guests, renames them through the game server's admin API to `Ariadne` (`--name`)
and `Melina` (`--partner`), and waits until the bots have put battles on the Sea Chart, one of them on the Agora
(`--battles`). A name must be one the server accepts. Then it records one continuous online take of the two players,
from the home screen to the battle's tally:

- **Home.** The Sea Chart with the bots' ships in port and their battles' banners on the islands. Ariadne picks Evadne
  and Melina picks Thessa. Melina opens the Agora's island window and presses Play, which starts a search for a partner
  at the Agora. Ariadne's chart shows the flare naming Melina. Ariadne opens the Agora's window, which lists Melina as
  looking for a partner there and the bots' battles under way, and presses Join Melina. The queue pairs them, and both
  pages go to the battle.
- **Battle.** A co-op battle on the Agora, played to its end and the tally after it (`--rounds`). Each page plays its
  own hero through the interface: each round Melina plays first, then Ariadne, preferring an attack and moving
  toward the nearest bandit, and then both end their turns. Before each of Melina's moves and attacks her pointer
  rests on the hex and she pings it, a moment before she acts, as the sidekick does
  ([`pings-and-signals.md`](../../docs/design/pings-and-signals.md)), so Ariadne's board shows Melina's pointer ring
  and her Here!, Attack! and Help! pings. Ariadne pings the target of her first attacks.

The take goes to two folders of `video-frames/`, which git ignores, with the same frame numbers:

- **`player/`**: Ariadne's screen, the main take, with `marks.json`, the frame of each scripted step of either
  player.
- **`partner/`**: Melina's screen.

Each holds `f00000.jpg` onward, `take.json` with its player's name and hero for `assemble.py`'s labels, and
`sheet.jpg`, a contact sheet of frames labelled with their numbers. Choose the cuts from those.

The pointer moves at a viewer's pace: `PACE` in `capture.py` stretches every glide and hold in the scenes, and the
recorded frame numbers with it.

The waits on the matchmaking screens and for the battle screen are small functions in `capture.py`, so a change to
those screens changes only them. They follow both the search dialog and the search panel over the chart
with its partner reveal, and the battle screen counts as shown only once the battle's entrance, where there is one,
has played out, so the take records the reveal and the entrance whole.

### The server and the bots

The pages' clocks fall behind the wall clock by many minutes over the take, while the game server and the bots run on
the wall clock. The script therefore starts the server with the options of `SERVER_ENV` in `capture.py`, without the
test timings of `e2e.toml`, and the bots (`--bots`) with the options of `BOT_PLAY`. The comments there say why each
is needed: the server must not kick the slow clients or end their turns, the battle must play the same every take so
a cut list stays valid, no bot may enter the co-op queue and be paired with a take's player, and the bots must play
slowly enough not to race in the video.

To record against a stack you started yourself, start the server with the options of `SERVER_ENV` as environment
variables (`python3 run_e2e.py --no-test --plain-server`), start the bot client on it with the options of `BOT_PLAY`,
and pass the page with `--url` and its admin API with `--admin`:

```bash
uv run tools/video/capture.py --url "http://localhost:<web>/?wsPort=<ws>&cdnPort=<cdn>" --admin http://localhost:<admin>
```

## Cutting

`assemble.py` takes segments in order:

- `TAKE:FIRST:LAST` is the frames FIRST to LAST of a take.
- `TAKE+TAKE:FIRST:LAST` is the same frames of two takes side by side, such as `player+partner:2400:2800`: each frame
  scaled into one half of the video, with an ink divider between them, over the first take's frame blurred and
  darkened, and each half labelled with its player's name on their hero's color (from `take.json`).
- `title:FRAMES` is the game's title card, the splash art with the wordmark over it, for that many frames.

After a segment:

- A `~` in front crossfades it from the one before over `--fade` frames, which hides the pointer jumping at a cut.
- `@X,Y,ZOOM` frames the part of the screen centered at X,Y, as shares of its width and height, at ZOOM times, and
  `@X,Y,ZOOM>X,Y,ZOOM` eases from one framing to the other over the segment. On a side-by-side segment it frames both
  halves alike.
- `#TEXT` at the end is a caption over the segment: a line of text in a marble caption box in the lower third, in the
  game's sentence lettering, as the Sea Chart's flare prints it. It fades in and out with the segment. Quote the
  segment for the shell:
  `'player:0:600#Every ship in port is another player'`.

`assemble.py --help` lists the encoding options.

A cut list belongs to the takes it was chosen from. With the fixed seed the battle plays out the same, but a frame
number can move by a few frames between takes, and the home screen's chart differs with what the bots do: check the
segments against `sheet.jpg` and `marks.json` after recording again.
