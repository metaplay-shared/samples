# AGENTS.md

How to develop in this repo. For what the project is see [`README.md`](README.md). For SDK concepts and APIs, use the
Metaplay docs.

Megaton is a multi-engine sample. The web client (Blazor) and the Unity client play in the same matches and share
`SharedCode/` and `ClientCore/` (see "Code shared between engines"). A change to shared code must keep every client
working.

Megaton is built on the Blazor starter project. The starter project's
[`AGENTS.md`](https://github.com/metaplay-shared/blazor-starter-project/blob/main/AGENTS.md) and
[docs](https://github.com/metaplay-shared/blazor-starter-project/blob/main/docs/project-structure.md) cover the
project structure, the web client's base, the test layers, the browser test harness, deploying, and the shared
gotchas and conventions. This file covers what is Megaton's own. The SDK is at `MetaplaySDK/`. Do not modify it.

The design docs are in [`docs/design/`](docs/design/). Update them in the same change as the implementation. Describe
what and why, and leave exact fields, codes and values in code and config. The SDK rules the entities are built on are
in [`docs/protocol.md`](docs/protocol.md). Update it when an actor comes to depend on another SDK behavior.

## Build & run

```bash
dotnet build Megaton.slnx           # everything: server, web client, tools, tests and the SDK projects

metaplay dev server                 # the server
metaplay dev botclient              # load-test bots that queue and play matches; needs the server
dotnet watch --project WebClient/WebClient.csproj   # the web client, rebuilt on changes; http://localhost:5290
python3 run_e2e.py --serve          # a temporary server and client on free ports, left running
# The Unity client is built and run from Unity: UnityClient/README.md.

dotnet run --project tools/GameConfigGen        # rebuild the game config archives from GameConfigSource/
dotnet run --project tools/GlobeBake            # rebake the globe, ClientAssets/Globe/world.bin
dotnet run --project tools/MatchScript          # record the scripted match, ClientAssets/Replays/showcase.bin
E2E_VIDEO_CAPTURE=1 python3 run_e2e.py --test-timeout 0 --output-dir <dir> --filter "FullyQualifiedName~VideoCaptureTests"   # each client's 60 fps video of it; docs/video-capture.md
```

## Tests

Give a feature unit tests and end-to-end tests in the same change that adds or changes it.

| Project | What it tests |
|---|---|
| `Backend/SharedCode.Tests/` | The match rules, and the client's matchmaking request tracking (`MatchmakingRequestState`). |
| `Backend/Server.Tests/` | Server-only logic: the matchmaker's rules and queue, the player actor's matchmaking, match seats. |
| `ClientCore.Tests/` | The client code in `ClientCore/`, without a browser: which screen shows and its texts, what the globe shows and when it starts over, the missiles a renderer draws, the baked globe data, the match screen's rules, the matchmaking flow, and the engine clients' session loop and reconnect policy. |
| `tools/GameConfigGen.Tests/` | The game config build, and that the committed archives match the sheets. |
| `ClientCore.Tests/ClientTesting/` | The autoplay scenarios of `ClientTesting/`, played on an imitation of a client. |
| `WebClient.Tests/` | End-to-end tests against a temporary stack: the web client's own with Playwright, and the autoplay scenarios on every client (`AutoplayTests`, `AutoplayReconnectTests`). |
| `UnityClient/Assets/Tests/` | The Unity client: the globe import and a smoke test of the shared match code under Unity's Mono (EditMode), and reaching the menu offline (PlayMode). See [`UnityClient/README.md`](UnityClient/README.md). |

```bash
dotnet test Backend/SharedCode.Tests/SharedCode.Tests.csproj
dotnet test Backend/Server.Tests/Server.Tests.csproj
dotnet test ClientCore.Tests
dotnet test tools/GameConfigGen.Tests
python3 run_e2e.py
python3 run_e2e.py --filter "FullyQualifiedName~MatchTests"   # other arguments are passed to dotnet test
```

Every end-to-end test client shares the one matchmaking queue, so a test that queues must hold `QueueLock`. The
end-to-end stack runs with a longer fill wait than the shipped one (`e2e.toml`), so a lone queued player stays queued
while a test checks the queue. The browser tests read the client's state as the autoplay scenarios do: `AutoplayState`
(`ClientTesting/Autoplay/AutoplayState.cs`), which `WebClient/Testing/TestStateHook.cs` hands the page.

Treat a slower test suite as a problem. When a change makes an existing test slower, or adds more run time than its
new tests need, fix that in the same change. A browser test that takes much longer than the others needs a reason,
such as a match it has to play. For browser tests:

- **Use a browser test only for behavior that needs the UI.** Put rules, edge cases and long sequences of play in
  unit tests.
- **Delete a test that only restates data**, such as a tuned value or a config item, or that repeats what another
  test proves.
- **Wait on state, never a fixed time.** `ExpectStateAsync` and Playwright's `Expect(...)` retry until the condition
  holds. To prove that something does not happen, wait for a state change that comes after the point where it would
  have happened, then check. Use a fixed wait only when no such state change exists.
- **Check several client values with one `ExpectStateAsync`** whose condition covers them all. Each separate read is
  a round trip to the page.
- **Never depend on another test's player or on test order.** The tests run in parallel.
- **Fix a test that passes only on a rerun.** The harness does not retry a failed test.

## Test code shared between clients

`ClientTesting/` is test code, kept apart from the game: nothing in `SharedCode/` or `ClientCore/` references it.
Its [README](ClientTesting/README.md) covers it. In short:

- **An autoplay scenario** (`match`, `queue`, `reconnect`) plays a client end to end the way a player does. It is
  written once, against `IAutoplayClient`, and every client runs the same one.
- **Each client implements `IAutoplayClient`** in a `Testing/` folder of its own, with its real buttons and its
  globe's own tap handling. Keep a client's test code there, and start each such file with the `TEST CODE` comment.
- **`WebClient.Tests/AutoplayTests.cs`** runs each scenario on each client, and one match with every client in it.
  A client that cannot run on the machine is skipped unless `E2E_REQUIRE_CLIENTS` lists it.
- **A feature every client has gets a scenario step**, not a test per client. A test of what only the web client
  has, such as offline mode, stays a Playwright test.

## Code shared between engines

`SharedCode/` and `ClientCore/` are written for every engine's client, not only the web client, and so is the test
code in `ClientTesting/`. A Unity client imports the folders as source, as local packages with `package.json`,
`*.asmdef` and the `.meta` files that Unity writes. Once a Unity project imports a folder, commit a new file's `.meta`
with it, and delete it with the file. Their .NET projects are in `ClientBuild/`, because Unity would import build
output inside a package folder.

- **C# 9, with every `using` stated.** That is what Unity compiles scripts as. `init` accessors and records are C# 9
  too but need a type Unity's class library lacks, so do not use them either.
- **Nothing Unity's class library lacks**, such as `System.Text.Json` and `HttpClient`. Code that loads a file
  belongs to the client that needs it, as `WebClient/Globe/WorldDataLoader.cs` does.
- **No engine or Blazor types.** `ClientCore/` holds what a screen decides, and each client draws it its own way.
  Put logic there when more than one client runs it. The web client's globe renderer is JavaScript, so do not move
  a copy of its drawing code there.
- **Texts that change are plain properties.** A text whose wording `ClientCore/` decides at runtime, such as the Play
  button's or the round result's title, is a property or method of the class that decides it, not a localization
  system. It has no emoji, which the engine clients' fonts lack. The web client adds its emoji in its markup. A fixed
  label, such as a button's name or a dialog's title, stays in each client's own layout (Razor, `.tscn`, `.uxml`).
- The projects in `ClientBuild/` compile both folders as C# 9, with the APIs Unity lacks banned as errors
  (`ClientBuild/Directory.Build.props`). They compile against the .NET 10 class library, so they do not catch
  `init`, records, or other APIs missing from Unity. Only a Unity compile does.

What `ClientCore/` decides, for each client to draw. This table is the one list of it, and the clients' READMEs link here.

| Where | What |
|---|---|
| `MatchmakingFlow` | The session's matchmaking: which screen shows (`ComputeScreen`, a `ClientScreen`), the menu's Play rules and its note, and the match-finding dialog's texts. The client tells it when a session starts and ends and whether it runs offline, and it sets the match models' listener. |
| `MatchPresenter` | What the screens and the globe show each frame: the screen, the match controls (`Hud`), the globe's scene and when the renderer starts over, the clock the missiles fly by, and the player's taps on the arsenal and the globe. |
| `MatchHud` | The match screen's controls and its hint line, the round's clocks, and the round's result. The web client shows the result's winner in bold with its own markup. |
| `MatchSceneSource`, `DemoSceneSource` | The globe's scenes in a match and on the menu, and when a new one is due. `MatchPresenter` runs them. |
| `WorldData` | The baked globe, read from its file with `WorldData.Deserialize`. |
| `GlobeFraming`, `GlobeOrbit` | The engine cameras' distance that frames the globe in an area, their orbit angles, and their zoom and pole limits. The web client sets the same limits in `globe.js`. |
| `SessionLoop`, `ReconnectPolicy` | The engine clients' session loop: connecting, reconnecting on its own or waiting for the player, and the connection overlay's texts. The web client's loop is in `WebClientBase/` and follows the same policy, and also reconnects when the page shows again. |
| `MissileTracker` | Which missiles a globe renderer launches, detonates or withdraws for each scene, and how far each one in flight has flown. The engine renderers use it. The web client's renderer is JavaScript and does the same in `globe.js`. |
| `MatchRecording`, `MatchReplay` | A recorded match, and its playback on a clock the client sets one frame at a time, which `MatchPresenter` shows from one nation's side instead of the live match. The clients capture their videos from it ([`docs/video-capture.md`](docs/video-capture.md)). |

`WebClientBase/` is the Blazor starter project's web client base, which every Blazor sample keeps identical, so it
does not use `ClientCore/`. The web client's session loop, reconnect policy and connection overlay stay there. The
engine clients take the same policy and texts from `SessionLoop`, so a change to either goes in both places.

Each client's own code is described in its README: the web client's in [`WebClient/README.md`](WebClient/README.md),
the Unity client's in [`UnityClient/README.md`](UnityClient/README.md).

`ClientAssets/` holds the files every client draws with, and each client brings them in its own way. The web client
links them into `wwwroot/` in `WebClient/WebClient.csproj`, and the Unity client imports the folder as a local package.

- `Globe/world.bin`: the baked globe, a `WorldData` (`ClientCore/Globe/WorldData.cs`) written by `tools/GlobeBake`
  (`WorldData.Serialize`). A client reads it with `WorldData.Deserialize`, which needs the SDK initialized.
  Changing `WorldData`'s members changes the file's format, so bake again in the same change.
- `Images/logo.png`: the logo on the main menu.
- `Replays/showcase.bin`: the scripted match the clients capture their videos from, a `MatchRecording` written by
  `tools/MatchScript`. Record it again when a change to the match rules breaks it, which `MatchReplayTests`
  reports.
- `Fonts/LilitaOne-Regular.ttf`: the display font, under the SIL Open Font License in `Fonts/LilitaOne-OFL.txt`. It
  is a TTF because Unity does not import WOFF2. The web client uses the same font as WOFF2 from `WebClientBase/`,
  which carries it for every Blazor sample.

### Files that differ from the starter project

The starter project lists files that every Blazor game keeps as they are. Megaton keeps them, except for two that
differ on purpose because more than one engine shares its client code. Do not copy the starter's version of either
over Megaton's.

- **`WebClient/WebClient.csproj`** references `ClientBuild/SharedCode.Client/`, `ClientBuild/ClientCore/` and the test
  project `ClientBuild/ClientTesting/`, links the files in `ClientAssets/` into `wwwroot/`, and roots `ClientCore` for
  the trimmer.
- **`SharedCode.Client.csproj`** is in `ClientBuild/SharedCode.Client/`, not in `SharedCode/`, because a Unity client
  imports `SharedCode/` as a package and would import the build output too. It targets `net10.0` as well as
  `net10.0-browser` so that `ClientCore.Tests` can run without a browser. It compiles as C# 9 with implicit usings
  off, as Unity does. With no project inside `SharedCode/`, `Backend/SharedCode/SharedCode.csproj` needs no `bin/`
  and `obj/` exclude.

The test harness files in `WebClient.Tests/` stay the starter's copies. Megaton's own helpers, such as the client URL
for fixtures that are not pages and the output directory, are in `WebClient.Tests/MegatonStack.cs`. The starter's
`CloudHostingTests` and `ConnectionOverlayTests` are not copied here: they test `WebClientBase/`, which is identical
to the starter's and is tested there.

## Unity client

`UnityClient/` is a Unity 6000.7.0b10 project for Windows and Android that imports `SharedCode/`, `ClientCore/`,
`ClientAssets/` and the SDK as local packages. Its manual is
[`UnityClient/README.md`](UnityClient/README.md): opening and running it, its tests, builds and autoplay, its code,
and its gotchas.

## Gotchas

- **The globe is rendered by JavaScript, not Blazor.** `Components/Globe/GlobeView.razor` hands
  `wwwroot/js/globe.js` declarative scene snapshots (`ClientCore/Globe/SceneState.cs`), and the renderer animates missile
  flights between them. The mounted globe pushes `MatchPresenter`'s scene when it has a new one: after a match event
  (a launch, an impact, the round's end) or the player arming or launching, at most once a frame, and every half second
  while missiles are in flight. Do not push one every frame.
- **Which clock the missiles fly by differs between renderers.** `ClientCore/Globe/SceneState.cs` explains it: an
  engine renderer reads the clock every frame, and only `globe.js` estimates it between scenes.
- **The UI renders on request, not on every frame.** `MetaplayClientService` turns `RenderEveryFrame` off. The UI
  renders after a match event, when the queue, the match or the matchmaking status changes, and periodically while
  in the queue or a match. Something new the UI shows that changes outside those must request a render.
- **The globe draws at 2 fps under browser automation.** Headless browsers usually render WebGL in software, where a
  frame costs about a CPU-second, so `globe.js` caps the frame rate when `navigator.webdriver` is set. The browser tests
  click cities through the control surface `globe.js` sets on the canvas (`canvas.globe.focusCity`,
  `screenPositionOf`).
- **three.js is served with the client.** `wwwroot/index.html` has an import map for the bare `three` and
  `three/addons/` names, which point at `wwwroot/lib/three/`. To upgrade three.js, replace that folder's files with
  the new version's `build/three.module.min.js`, the `examples/jsm/` addons that `globe.js` imports, and their
  dependencies.
- **The player's match pointer is server-only.** `PlayerModel.CurrentMatch` is `[ServerOnly]`, and `PlayerActor`
  changes it outside actions and persists it at once. The client learns which match it is in from the
  entity association, through `MatchClient`.
- **The player forgets a match when its round ends.** The match actor casts `PlayerMatchEndedMessage` to its
  players' actors, which clear the pointer. The session stays in the match for the result screen
  (`PlayerActor._sessionMatch`), and a later session starts on the menu. A match that refuses a session is the
  fallback that clears a pointer the message did not.
- **The matchmaker has no model and no subscribers.** `MatchmakerActor` is a plain singleton entity actor that keeps
  the queue (`MatchmakingQueue`) in memory. No client sees the queue. It never shuts down, because the SDK's default
  would stop an entity without subscribers and lose the queue.
- **A search lives on the player actor.** The player actor puts the player in the queue and takes them out with
  casts, and holds `_isSearching` for the session. It ends a search that got no match within
  `MatchmakingOptions.SearchTimeout`, because a matchmaker that restarted has forgotten the player. That timeout is
  derived from the fill wait, so it always outlasts the fill wait plus a match setup.
- **Nobody answers a seat.** The matchmaker casts each seated player's actor their seat
  (`Backend/Server/Matchmaking/MatchmakingMessages.cs`) and does not hear back. The match gives a nation to its
  player when the player's session joins, and the CPU plays it until then (`MatchActor.SetUpModelAsync`).
- **The player actor decides between a cancel and a seat.** It takes a seat only while searching and while the
  client is connected (`Model.IsClientConnected`), and it handles one message at a time.
- **The client learns matchmaking outcomes from messages.** The player actor answers every Play and Leave queue
  with exactly one `MatchmakingStatusUpdate`. A Queued answer carries the longest the player still waits, as a
  duration the client counts down. `MatchmakingSearchEnded` is the one message the server sends unprompted. Start
  now gets no answer. The match arrives as an entity association. Every client, through `ClientCore`'s
  `MatchmakingFlow`, and the bots track the requests and answers with `MatchmakingRequestState`.

## Conventions

- A nation is a match participant, human or CPU, keyed by an `EntityId`: a human's player id, or a random
  `EntityKindGame.CpuNation` id that no actor owns. Only send player messages to `EntityKindCore.Player` ids.
- A missile's id is its launcher's seat index and launch number packed into an int (`MissileIds`), so it is unique
  without a match-wide counter and fits a JavaScript number.
