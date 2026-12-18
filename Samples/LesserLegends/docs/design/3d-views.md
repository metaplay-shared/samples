# The 3D Module

The battle board, the home screen's Sea Chart and the hero standees are drawn by one three.js module, built from
`board/`. This doc covers how it is built and loaded, what the client gives it, how it
renders, and its budgets. What it should look like is in
[`visual-identity.md`](visual-identity.md#3d-direction-inked-diorama), and the camera in
[`input.md`](input.md#the-camera).

## The bundle

The build writes the module with its art into `WebClient/wwwroot/board/`, all committed, so the web client builds
without Node:

- **`board.js`** is the code only, minified. It keeps its name, so the client always asks for the current one.
- **`assets/`** is the art, each file named by a hash of its content, so a browser keeps it until it changes. The
  models come in two packs, one per view: `chart-models` for the Sea Chart and `board-models` for a battle.
  `chart-ground` is the Sea Chart's ground for the game config's islands, worked out at build time by the same
  code the chart runs (`board/chart-ground.ts`), with the sea's colors baked into a texture. The standee pictures
  are WebP.
- **`preload.js`** is started by `index.html` as the page loads.

A pack (`board/pack.ts`) is one file of JSON and the typed arrays it names, which the page uses where they lie in
the download, without parsing or copying them. Each file is fetched once a page. `board/asset-list.ts` says which
art goes in which file, and `board/build/` holds the build's own code, which runs in Node.

Rebuild after changing anything under `board/`, and commit everything the build writes:

```bash
vp run build:board        # writes WebClient/wwwroot/board/
```

`vp test` fails while the committed build is not what the sources build (`board/build/build.test.ts`). For that to
hold on every machine, the build bakes the chart's ground with Math functions of its own
(`board/build/portable-math.ts`): an engine's `Math.sin` and the like may differ in the last bit between Node
versions and processors.

`board/lookdev/` is a look test of the board alone, on a sample island and state of its own (`vp run lookdev`),
and `board/lookdev/chart.html` one of the chart.

## Loading

The module's work is moved ahead of the moment a screen needs it:

1. **As the page loads,** `index.html` runs `preload.js`, so `board.js` and the home screen's art download while
   .NET starts, not after. The art comes from the client's own files, in offline mode too.
2. **While .NET starts,** `index.html` builds the Sea Chart (`prepare()` in `chart-bridge.js`), before the home
   screen has a state to give it, with the islands baked into the build. By the time the home screen mounts, the
   chart's art is usually read, its scene made and its programs compiled, so mounting only shows it. The work runs
   on the page's main thread alongside .NET's start, so the home screen appears a little later and the chart
   appears sooner after it. The slower the network, the more of the work fits into time the page would spend
   waiting on downloads. In the store app this happens after the live update.
3. **Once the chart has drawn its first frame,** the battle's art is fetched in the background, the board's shared
   parts are made and its programs compiled, a few to a task, so the chart keeps its frame rate and the first
   battle opens without compiling anything.

The chart is built whatever the first screen is, as it is kept for the page. With `?chart=off` its art is not
preloaded and it is not built. An island the build does not know, from a newer game config than the client's, is
built in the browser instead, which costs the chart about a second.

## One renderer for the page

The chart, the board and the hero standees draw with one canvas and one WebGL renderer (`board/stage.ts`), made
when the page starts building the chart (with `?chart=off`, when a view is first shown) and kept until the page
closes. Making a WebGL context and compiling its shader programs costs most of a second, browsers allow only a few
contexts at once, and everything uploaded into a context is lost with it. One kept context is what lets returning
to the home screen and starting a battle meet their [budgets](#budgets).

- **Blazor never renders the canvas.** A screen gives its view an empty element to draw in, and the view moves the
  canvas into it. Leaving a screen takes the canvas off the page and keeps what the view built.
- **One view draws at a time.** The chart and the board are views, and only the one shown draws. A view not shown
  costs nothing per frame. Each view sets every renderer setting it depends on before each frame, so no view's
  look depends on what drew before it.
- **What persists.** The chart is made once a page and keeps its scene between visits of the home screen. It is
  built again only when its state has an island it was not made with. The board keeps what every battle shares:
  its models, materials, textures and compiled programs. A battle builds only its island, its pieces and its
  screen-sized render targets, and frees them when it ends.
- **The hero standees** are drawn in a corner of the shared canvas and copied onto each standee's own small
  canvas, in the same frame as the chart, which then draws over the whole canvas.
- **A lost context.** When the browser restores a lost context, three.js uploads what the chart draws again as it
  draws it, because the chart's art, its baked sea included, is kept in the page. The chart draws its shadows
  again and is otherwise kept. The board's shared parts are dropped, not freed, and the next battle makes them
  again.

## What the client gives the board

The module exports `createBoard(host, options)`, which draws in the element `host`; the options and their types
are in `board/scene.ts` and `board/types.ts`. It builds the island from the map it is given and draws whatever state
it is given each frame; it never changes that state. Every position is in axial hex coordinates (`q`, `r`), the same
as the game's `Hex`.

**The inset** is the screen pixels the interface panels cover, so the board frames the map in the space left. The
framing fits the island's own hexes and the figures standing on them into that space (`shiftedFramingDistance` in
`board/camera.ts`), so a small island is drawn as large as a big one. The figures stand up from the island's far edge,
so the island reaches higher above the point the camera looks at than it goes below it. The view is shifted to center
the island's height in the space (`framedRise`), and the camera comes as close as that height allows. A new inset on a mounted board centers the
board in the new free space, and frames it again only until the player first moves the camera, so a panel that
changes size never takes the view away from the player.

**The bridge.** `board-bridge.js` (`WebClient/scripts/board-bridge.ts`) mounts the board. The screen passes the terrain
to `mount` as records, which Blazor serializes. The bridge measures the inset itself from the boxes of the left panel
and the tray, and gives the board a new one whenever a panel appears, goes or changes size, and when the window resizes
or the screen turns. The panels' sizes depend on the screen and the pointer, so no fixed inset could match them. The
bridge clears the state with each mount, so a new battle never draws the last one's pieces or effects.
`window.lesserLegendsBoard.isReady()` is true once a board is mounted and has the battle's first state.
`chart-bridge.js` does the same for the Sea Chart (`board/chart.ts`).

### The state the board draws

The state comes through `setState` as JSON from `BattlePresenter.ToJson`, and its shape is the `BoardState` type
in `board/types.ts`, which documents each field. The board reads the state every frame, so a one-shot effect
carries an `id` and the board plays each id once.

**Names are held to both sides.** Every name the client sends the board or the chart, such as a highlight's
`kind`, an effect's `type`, a terrain or a tier, is an enum on the client, so it cannot send a name it has not
declared. The board falls back to a stand-in for a name it does not know, with one console warning a page, and
never stops drawing. A test on each side holds the two to the same names: the client writes a sample of every name
it can send, and the board checks each against its types and tables.

## Rendering

- **Two full-screen passes.** Only two passes cover every pixel: the scene, and the print finish, which adds the
  glow (drawn at reduced size), maps the tones and draws the picture to the canvas.
- **Multisampling** is the largest per-pixel cost: the board uses few samples, and none on dense displays
  (`board/scene.ts`).
- **The render scale adapts.** The board and the Sea Chart lower their render scale, down to a floor, when frames stay
  slow, judged by the median of a window of frames so a single hitch does not count, and
  go back if fewer pixels do not help (`board/render-scale.ts`). A display shows frames only at its refresh, so a
  small step often shows no gain: a drop is judged only at its end. The board keeps its scale from one battle to
  the next. The scale changes only how many pixels are drawn, never the camera. Halftone and dot-screen patterns
  are in screen pixels.
- **The lite renderer** (`?renderer=lite`) is for browser tests
  ([`../web-client.md`](../web-client.md#the-start-query)). `board/render-config.ts` holds every view's features and the
  presets that set them.

**The art's sources.** `tools/sculpt.py` builds every model from distance-field shapes and bakes color, corner
shading, glow and gloss into vertices (`uv run tools/sculpt.py [model ...]`), writing `board/models/`.
`tools/standees.py` cuts the standees and bakes the whole outline into them, with the color band as a shape the
board prints in the owner's color.

## Budgets

Treat a change that goes over a budget as a bug. Give before and after numbers in the pull request, with the
machine's load average.

**The Sea Chart's frame.** The chart is on screen whenever the home screen is. Measure in its look test
(`board/lookdev/chart.html`) at 1600×900 on the development machine's GPU, a fast one, with vsync off and the
`gpuTimer` option. Weaker devices get several times less.

| Measure | Default view | `?ships=300` (300 ships, 150 battles) |
|---|---|---|
| Frame time | 2.5 ms | 5 ms |
| Script per frame | 1 ms | 2 ms |
| Triangles | 300k | 1M |
| Draw calls | 60 | 60 |

Draw calls must not grow with the number of ships or battles.

**Load times,** measured in the real client on the full board with the GPU, at 1600×900, in a fresh browser
profile. For first load, serve the published client as the CDN does (`python3 run_e2e.py --serve-static`, with the
game server of `python3 run_e2e.py --no-test`).

| Measure | Target |
|---|---|
| First load at 50 Mbit/s and 40 ms round trip: navigation start → chart's first frame | 3.5 s |
| First load: home screen shown → chart's first frame | 1.2 s |
| Back on the home screen: leave confirmed → chart's first frame | 150 ms |
| Battle start: battle screen shown → board's first frame | 200 ms for the first battle, 100 ms after |

A change that moves work from the build into the page, or adds to the home screen's downloads, breaks the first
two targets. One that makes a new context or compiles programs when a screen opens breaks the last two.
