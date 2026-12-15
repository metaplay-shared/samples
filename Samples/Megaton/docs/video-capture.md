# Video capture

How Megaton's clients capture videos of the same match that run at an even 60 fps and are in step with each other,
for a showcase that shows the web, Godot and Unity clients side by side.

## Why offline

Recording a screen in real time gives an uneven frame rate: a frame that takes longer to draw is dropped or shown
twice, and the network's timing differs between the clients. So a client does not record a live match. It plays a
recorded match back on a clock that it sets itself, one frame at a time: frame `n` shows the match at `n / 60` seconds,
however long the frame takes to draw. Every client plays the same recording on the same clock, so frame `n` of each client's video shows the same
moment of the match.

## The recorded match

`ClientAssets/Replays/showcase.bin` is a `MatchRecording` (`ClientCore/Replay/MatchRecording.cs`), written with the
SDK's serializer by `tools/MatchScript`:

- the match at tick 0, in its briefing: four nations, three players named Web, Godot and Unity, and a CPU nation, on
  four neighbouring blocs;
- the players' launches, each with the tick it runs at and the tick from which the player shows the warhead armed;
- the last tick a playback shows;
- the latitude and longitude the camera faces, over the Atlantic, from where all four blocs are in view.

The CPU nation is not recorded: it plays from the match's own ticks, as on the server. The match logic is
deterministic, so every playback shows the same match. The tool's script uses fixed seeds, so it writes the same file
every run. Record it again after a change to the match rules: `MatchReplayTests` fails when the recording does not
play as recorded.

```bash
dotnet run --project tools/MatchScript
```

## The clock

`MatchReplay` (`ClientCore/Replay/MatchReplay.cs`) plays a recording back. The client sets its clock to each frame in
turn (`SeekToFrame`), and `MatchPresenter.Update(MatchReplay, EntityId)` shows the match from one nation's side, in
place of `Update(MetaTime)`. At 60 fps and 10 ticks a second, a tick lasts six frames.

Everything that moves with time follows the clock, not the device's:

| What | Clock |
|---|---|
| The match: phase, warheads, missiles, impacts | `MatchReplay.Model`, ticked to the clock's tick |
| Countdowns, charge rings, missile flight | `MatchReplay.CurrentTickFractional`, through `MatchPresenter.CurrentTickFractional` and `MatchHud` |
| When a scene is due, a pending launch's timeout | `MatchReplay.Now`, passed where a live client passes the device's time |
| The armed warhead and its target reticles | `MatchReplay.ComputeArmedWarhead`, which the presenter applies to `MatchHud` |
| The renderer's own animation: pulses, detonations, reticle shimmer | The client's frame time, `n / 60` seconds |
| Screen animations: pop-ins, slide-ins, pulses | The client's frame time |

## One scenario for every client

Capturing is the `video` scenario of the autoplay tests (`ClientTesting/Autoplay/VideoScenario.cs`,
[`ClientTesting/README.md`](../ClientTesting/README.md)). It is the same loop on every client:

1. wait until the client shows the recording;
2. for each frame `n` from 0: show frame `n`, then save what the screen shows as `<directory>/<n:00000>.png`.

A client takes part by implementing two methods of `IAutoplayClient` next to the ones the other scenarios use:

| Method | What the client does |
|---|---|
| `ReadReplayFrameCountAsync` | Returns the recording's frame count, or 0 while it shows no recording yet. |
| `ShowReplayFrameAsync(n)` | Sets every clock in the table above to `n / 60` seconds, and returns once the frame is drawn. |

`CaptureAsync`, which the other scenarios save their screenshots with, saves the frame.

## Capturing

```bash
E2E_VIDEO_CAPTURE=1 python3 run_e2e.py --test-timeout 0 --output-dir <dir> --filter "FullyQualifiedName~VideoCaptureTests"
E2E_VIDEO_CAPTURE=1 python3 run_e2e.py --test-timeout 0 --output-dir <dir> --filter "Name~Video&Name~web"   # one client
```

The commands turn off `run_e2e.py`'s hang limit, because one video is a single test that outlasts it.

`WebClient.Tests/VideoCaptureTests.cs` runs the scenario on each client that can run on the machine, through the
client's launcher (`WebClient.Tests/Autoplay/`), and leaves in `<dir>/video/`:

- `<client>/frames/00000.png` and on, 896x1792;
- `<client>.mp4`, encoded with ffmpeg, which must be on the path.

Without `E2E_VIDEO_CAPTURE=1` the same fixture is a test: it saves the first second and a half of frames and checks that
they are numbered without gaps and that the screen changes. `E2E_VIDEO_CAMERA=<lat>,<lon>` faces every client's
camera there instead of where the recording says.

Each launcher starts its client on the showcase recording from the seat of the player with the client's name
(`ClientLauncher.ShowcaseSeat`): 0 Web, 1 Godot, 2 Unity.

## Switches

A client shows a recording when it is started with these. They are the client's own switches
(`ClientCore/Replay/ReplayOptions.cs`), apart from the scenario's:

| Web query | Engine command line | Meaning |
|---|---|---|
| `megaton-replay=<url>` | `megaton-replay <file>` | Show the recording instead of playing. The web page also needs `offline`. Its clock stands still until the scenario sets it. |
| `megaton-replay-seat=<n>` | `megaton-replay-seat <n>` | The seat whose side the screens show, from 0. Default 0. |
| `megaton-camera=<lat>,<lon>` | `megaton-camera <lat>,<lon>` | Face the camera here instead of where the recording says. |
| (the test process plays the page) | `megaton-autoplay video` | Run the video scenario, then quit. |
| | `megaton-capture <directory>` | Where the scenario saves the frames. |
| | `megaton-frames <count>` | Save only the first frames. |

## The web client

The scenario runs in the test process, which plays the page through Playwright
(`WebClient.Tests/Autoplay/WebClientLauncher.cs`). It opens the page offline in headless Chromium at 448x896 CSS
pixels and a device scale of 2, so its frames are 896x1792. For each frame it calls `showFrame(n)` of
`wwwroot/js/capture.js` and takes a screenshot. `showFrame`:

1. sets the globe renderer's clock (`globe.js` `setTime`), which the renderer reads each scene's tick against;
2. sets the playback's clock (`Testing/TestStateHook.cs`), and waits until the client's next frame has shown it: the
   presenter's update, the globe's scene and the screens' render;
3. pauses every CSS animation and sets it to how long it has run on the capture's clock;
4. draws the globe (`globe.js` `renderFrame`).

With a recording shown, `globe.js` runs no render loop of its own, and places its stars and detonation sparks with
random numbers from a fixed seed.

## The engine clients

An engine client runs the scenario inside the client, like the other autoplay scenarios, and shows a recording in
these steps:

1. Call `ReplayPlayback.TryCreateFromArguments` at startup, with a listener that calls
   `MatchPresenter.OnMatchChanged`. With a playback, do not connect to a server. With an error, log it and quit
   with 1.
2. Call `ReplayPlayback.Update(presenter)` once in each frame, in place of the live `MatchPresenter.Update`, and draw
   what the presenter says, as in a live match. Move the missiles by `MatchPresenter.CurrentTickFractional`.
   `ReplayPlayback.SetFrame` sets the frame the scenario asks for.
3. Drive everything else that moves with time from the frame, `frame / 60` seconds: shader time, particles, UI
   transitions and pulses. Do not use the device's clock or the engine's real-time clock.
4. Face the camera where `ReplayOptions.ComputeCameraDirection` says: where `megaton-camera` says, or else where the
   recording says.
5. `ShowReplayFrameAsync(n)` sets the frame and completes after the engine has drawn it. `CaptureAsync` saves the
   drawn frame. Render at 896x1792, or at least at a 1:2 aspect.

How each engine keeps to the frame:

- **Godot**: the client keeps its own clock, `FrameClock`, which every animation reads instead of `delta`, tweens or
  particle nodes. The root node sets it to the frame at the start of each engine frame, and the adapter returns from
  `ShowReplayFrameAsync` after the engine has drawn that frame (`RenderingServer.FramePostDraw`). The adapter sets
  the window to 896x1792, so the client needs a display with room for it: under WSLg, `DISPLAY=:0`,
  `E2E_GODOT_DISPLAY_DRIVER=x11` and `GALLIUM_DRIVER=d3d12`.
- **Unity**: a playback sets `Time.captureFramerate = 60`, so `Time.time` and `Time.deltaTime` advance 1/60 s per
  frame however long the frame takes, and the particles and the screens' animations follow them. UI Toolkit panels
  animate by `Time.realtimeSinceStartupAsDouble` by default, not by `Time.time`, so the client animates its pops by
  `Time.time` and turns its buttons' USS transitions off in a playback. The adapter holds the clock still with
  `Time.timeScale = 0` and lets it run for the one engine frame in which it shows each frame of the recording. The
  launcher opens a 448x896 window, and the adapter saves each frame at twice that size.

## Encoding and composing

Every client's frames are encoded the same way (`VideoCaptureTests.Encode`):

```bash
ffmpeg -framerate 60 -i frames/%05d.png -c:v libx264 -preset slow -crf 16 -pix_fmt yuv420p -r 60 -movflags +faststart web.mp4
```

Each client's video has `FrameCount` frames of the same recording, so laying them side by side frame by frame puts
them in step.
