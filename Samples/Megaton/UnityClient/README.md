# Megaton Unity client

The Megaton client for Windows and Android, made with Unity 6000.7.0b10 (Unity 6.7), the Universal Render Pipeline,
UI Toolkit and the Input System. It plays the same game as the web client, against the same server, in the same
portrait layout and visual style.

What the screens and the globe show is decided in [`ClientCore/`](../ClientCore/), which every client shares, and
this client draws it. The table in [`AGENTS.md`](../AGENTS.md#code-shared-between-engines) lists what each part of
`ClientCore/` decides.

## Open and run

Open this folder with Unity 6000.7.0b10 and play `Assets/Scenes/Main.unity`. The Editor connects to the environment
selected in **Metaplay > Environment Configs**: `localhost` (the default) needs `metaplay dev server` running, and
`offline` reaches the main menu only.

`Packages/manifest.json` imports the SDK (`MetaplaySDK/Client`), `SharedCode/`, `ClientCore/`, `ClientAssets/` and
the test code in `ClientTesting/` as local `file:` packages, so Unity compiles the shared code from source and writes `.meta` files into those folders.
Commit a new file's `.meta` with it. The logo and the display font, Lilita One, come from `ClientAssets/` in place
(`Packages/io.metaplay.samples.megaton.clientassets/` in USS), with their import settings in the `.meta` files
there. Inter, the body font, is in `Assets/UI/Fonts/`. Both fonts are under the SIL Open Font License, which is next
to each.

The built-in config, `Assets/StreamingAssets/SharedGameConfig.mpa`, is the shared archive that
`dotnet run --project tools/GameConfigGen` writes for every client. It is here because the SDK reads a Unity
client's built-in config only from `StreamingAssets/`.

## Tests, builds and autoplay

Run these from this folder, with the Editor closed. `Unity` is the Editor's executable.

```bash
# Tests: the globe import and a smoke test of the shared match code under Unity's Mono (EditMode), and reaching the
# menu offline (PlayMode). The Editor's Test Runner window runs them too.
Unity -batchmode -projectPath . -runTests -testPlatform EditMode -testResults EditMode.xml
Unity -batchmode -projectPath . -runTests -testPlatform PlayMode -testResults PlayMode.xml

# The development player for the Editor's platform, into Builds/Win64/ or Builds/Android/.
Unity -batchmode -quit -projectPath . -buildTarget Win64 -executeMethod Game.UnityClient.Editor.MegatonBuild.BuildFromCommandLine -MetaplayActiveEnvironmentId localhost

# The autoplay scenarios on that player, against a temporary game server (needs the .NET SDK).
E2E_UNITY_CLIENT=Builds/Win64/Megaton.exe python3 ../tools/run_unity_autoplay.py
```

Metaplay's CI builds both players and runs the EditMode tests and the autoplay scenarios with GameCI. The PlayMode test
runs only locally.

### Autoplay (test code)

The end-to-end tests play this client with the autoplay scenarios every Megaton client shares
([`ClientTesting/`](../ClientTesting/README.md)): `match`, `queue`, `reconnect` and `video`.
`Assets/Code/Testing/AutoplayDriver.cs`, in the `Megaton.Client.Testing` assembly, is how they reach this
client: a press goes to the screens' own buttons, and a tap goes through the globe's controls where the globe draws
the city. Nothing in the game's assembly references it.

A development player plays a scenario when its command line asks for one, and quits with exit code 0 when the
scenario passed and 1 otherwise. A release player ignores these switches.

| Switch | What it does |
|---|---|
| `-megaton-autoplay [scenario]` | Play `match` (the default), `queue`, `reconnect` or `video`. The `reconnect` scenario needs the test that stops and starts the game server. |
| `-megaton-capture <dir>` | Save a screenshot of each screen on the way as a PNG in `<dir>`. A player in batch mode saves none. |
| `-megaton-timeout <seconds>` | Fail the run when it takes longer. |
| `-megaton-signals <dir>` | In `match` and `queue`, press Play only once the file `play` exists in `<dir>`, and in `match` press Start now only once `start-now` does, so that a test can have clients of any engine join one match. |
| `-megaton-frames <count>` | In `video`, save only the first frames. |
| `-server-port <port>`, `-cdn-port <port>` | Connect to a game server and its CDN on these ports of the environment's host, such as a local server started on free ports (`Assets/Code/DevelopmentServerPorts.cs`). Not only for autoplay. |
| `--GuestCredentialsSlot <name>` | The SDK's switch for the guest account to play as. A new name is a new player. |
| `-megaton-camera <lat>,<lon>` | For showcase captures: at the start of a match, face the globe from that latitude and longitude in degrees, such as `7,10`, instead of from the player's own cities. The web and Godot clients take the same switch, so each can show the same match from a nearby view. Works without `-megaton-autoplay`. |

## Video capture

A development player can show a recorded match instead of connecting, without a server, and the `video` autoplay
scenario saves it as the frames of a 60 fps video that is in step with the other clients'
([`docs/video-capture.md`](../docs/video-capture.md)).

```bash
# From the sample's root: <dir>/video/unity.mp4, from seat 2's side (Unity's).
E2E_VIDEO_CAPTURE=1 E2E_UNITY_CLIENT=UnityClient/Builds/Win64/Megaton.exe python3 run_e2e.py --test-timeout 0 --output-dir <dir> --filter "Name~Video&Name~unity"
```

The player's own switches for a recording, which also work without the scenario:

| Switch | What it does |
|---|---|
| `-megaton-replay <file>` | Show the recorded match in the file, a `MatchRecording`, instead of connecting. Without the scenario, each rendered frame shows the next frame of the recording. |
| `-megaton-replay-seat <n>` | The seat whose side the screens show, from 0: 0 Web, 1 Godot, 2 Unity. Default 0. |
| `-megaton-camera <lat>,<lon>` | Face the globe from there instead of from where the recording says. |

A playback sets `Time.captureFramerate` to 60, so `Time.time` and `Time.deltaTime`, and with them the particles and
the screens' pops, advance 1/60 s per frame however long a frame takes. In the scenario the adapter
(`Assets/Code/Testing/AutoplayDriver.cs`) holds the clock still with `Time.timeScale`, and lets it run for the one
engine frame in which it shows each frame of the recording. It saves 896x1792 frames: a 896x1792 window as it is, or
a smaller one of the same aspect at a whole multiple of its size, as the launcher's 448x896 window at twice its size.
A taller window than the screen does not open at its size.

The tests start the player with `-batchmode -nographics`, where the screens' buttons and the globe's city taps work
as they do in a window. The log has the connection's and the screen's changes as `[Megaton] Connection: ...` and
`[Megaton] Screen: ...` lines, and the scenario's steps as `[Autoplay] ...` lines, ending with `PASSED:` or
`FAILED:` and the reason.

## Code

| Path | What it holds |
|---|---|
| `Assets/Code/ApplicationStateManager.cs` | The SDK with the match sub-client, and ClientCore's `SessionLoop`, `MatchmakingFlow` and `MatchPresenter`. |
| `Assets/Code/Globe/` | The globe: the imported world (`GlobeAsset`), the renderer that draws ClientCore's `SceneState` with the missiles of ClientCore's `MissileTracker`, the cities, missiles and effects, the camera, the input, and `GlobeDirector`, which shows the presenter's scenes and turns city taps into launches. |
| `Assets/Code/UI/` | The screens, one class per UXML file in `Assets/UI/`, and the custom elements drawn with `Painter2D`. |
| `Assets/Code/Editor/` | The importer of `ClientAssets/Globe/world.bin`, and the player build. |
| `Assets/Code/DevelopmentServerPorts.cs` | The `-server-port` and `-cdn-port` switches of a development build. |
| `Assets/Code/Testing/` | Test code, in an assembly of its own: how the shared autoplay scenarios play this client. |
| `Assets/Prefabs/`, `Assets/Rendering/` | The globe, city, missile and effect prefabs, their shaders, materials, meshes and textures, the URP asset and the post-processing volume, with bloom off. |
| `Assets/Tests/` | The EditMode and PlayMode tests. |

- **The presenter lives in `ApplicationStateManager`.** `ApplicationStateManager.Presenter` is ClientCore's
  `MatchPresenter`, made from the imported globe's topology. The screens read its `Screen`, `Hud` and `Layout`, and
  `GlobeDirector` reads its scenes, so neither goes through the other. `ApplicationStateManager` runs first in the
  frame (`DefaultExecutionOrder`), so both read the same frame's state.
- **The session loop is ClientCore's `SessionLoop`.** The connection overlay shows while it is not connected, with
  its title, text and Reconnect or Play here button.
- **The globe is imported, not read at run time.** `Assets/Code/Editor/WorldDataImporter.cs` turns `world.bin` into a
  `GlobeAsset` with meshes for the land, coastlines, frontiers and grid. It is an override importer for `.bin`, chosen
  by `ClientAssets/Globe/world.bin.meta`, and it reads the file with `WorldData.Deserialize`, which needs the SDK
  initialized in the Editor. It flips the bake's right-handed z, so Unity's globe is not mirrored. Rebaking the globe
  reimports it.
- **The renderer reads the clock every frame.** `GlobeRenderer` has a `MissileTracker` reconcile the missiles with the
  latest scene and advance their flights by the presenter's clock, as
  [`ClientCore/Globe/SceneState.cs`](../ClientCore/Globe/SceneState.cs) describes. It draws the cities, the missile
  trails and the effects, and fades and pools the trails itself. The cities of a bloc share one material per part,
  so the SRP Batcher draws them together.
- **The screens are one UXML and USS pair each** in `Assets/UI/`, under `Main.uxml`, with the shared variables and
  controls in `Theme.uss`. `GameUi` shows the screen the presenter picks, with the texts and rules from
  `MatchmakingFlow` and `MatchHud`; the colours and the layout are the client's own. Containers that only lay out let
  the pointer through to the globe (`picking-mode="Ignore"`), and `GameUi.IsOverControl` keeps a press on a control
  from turning the globe. The city labels move by their translation, which does not lay the panel out again.

## Gotchas

- **Build only for the Editor's active platform.** The SDK names the generated serializer after the platform the
  scripts were compiled for, so start Unity with `-buildTarget`. An Android build needs an environment that is not
  on localhost, and the Android build support module for this Unity version.
- **Unity 6.7 has its own `UnityEngine.EntityId`.** Files that use Metaplay's add `using EntityId = Metaplay.Core.EntityId;`.
- **Unity blends in linear space, the web client in sRGB.** The project keeps Unity's Linear colour space, so a
  see-through colour shows brighter than the same alpha does in the web client. A light colour over the dark globe or
  panel takes the web's alpha raised to the power 2.2 (land 0.30 becomes 0.071), and a dark surface over the globe,
  such as a dialog or the HUD's panels, takes 1 - (1 - alpha)^2.2. The materials, the USS and the colours drawn in
  code follow this, so a new colour needs it too.
- **USS transitions run on real time.** UI Toolkit animates them, and its scheduler, by the real-time clock, not by
  `Time.time`, so a capture would show them at different frames each run. The screens' pops are `PopAnimations`,
  on `Time.time`, and a recorded match's buttons change at once (`.mt-replay` in `Theme.uss`). Animate by
  `Time.time` and `Time.deltaTime`, not by the unscaled or the real-time clocks, which a capture does not set.
- **Effects take their random numbers from a seed.** `GlobeEffect.Play` takes one, a detonation its missile's id,
  so a capture shows the same particles every run.
- **Only a Unity compile checks the shared code fully.** The `ClientBuild/` projects do not catch APIs that Unity's
  class library lacks, so compile here, or run the EditMode tests, after a change to `SharedCode/` or `ClientCore/`.
