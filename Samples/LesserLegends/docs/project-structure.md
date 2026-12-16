# Project structure

The projects and folders, and which files the game shares with Metaplay's Blazor starter project.

## The projects

| Path | What it is |
|---|---|
| `SharedCode/` | Game logic that both the client and the server run (namespace `Game.Logic`): the battle and its rules, the player model and its actions, and the config classes. `SharedCode.Client.csproj` compiles it for the web client against `Metaplay.Client`. |
| `Backend/SharedCode/` | Compiles the same `SharedCode/` sources for the server against `Metaplay.Cloud`. |
| `Backend/Server/` | The game server. Code only the server runs lives here (namespace `Game.Server.*`), with the built config archive and the database migrations. Its runtime options are in `Config/`. `Backend/Deployments/` holds an example of a cloud deployment's Helm values. |
| `Backend/BotClient/` | The bot client (`metaplay dev botclient`). It plays battles with the sidekick policy, at a person's pace or at full speed for a load test. |
| `Backend/SharedCode.Tests/`, `Backend/Server.Tests/` | Unit tests ([`testing.md`](testing.md)). |
| `WebClientBase/` | The game-independent part of the web client, shared with the starter project. |
| `WebClient/` | The game's Blazor WebAssembly app, and in `scripts/` the TypeScript of the page's own scripts ([`web-client.md`](web-client.md#the-browser-build)). |
| `WebClient.Tests/` | The browser tests, and client tests that need no browser. |
| `board/` | The source of the 3D board and the Sea Chart, with a look test (`vp run lookdev`). Its build writes `WebClient/wwwroot/board/` ([`design/3d-views.md`](design/3d-views.md)). |
| `GameConfigSource/` | The game config's CSV sheets ([`README.md`](../GameConfigSource/README.md)). |
| `tools/` | Build tools and their tests: the game config build, the serializer generator and the live update manifest writer, which the `WebClient` build and publish run, the scripts that make the board's models and figures, and the video recorder ([`README.md`](../tools/video/README.md)). |
| `package.json`, `vite.config.ts`, `vite.scripts.config.ts`, `tsconfig.json`, `patches/` | The Vite+ (`vp`) setup that builds and tests `board/` and `WebClient/scripts/`, with a patch to `vite-plus`. |
| `mobile/` | The store app, a Capacitor project with its own `package.json` ([`publishing.md`](publishing.md#building-the-store-app)). |
| `run_e2e.py`, `e2e.toml`, `tools/e2e-stack.slnx` | The browser test harness ([`testing.md`](testing.md#the-e2e-harness)). |
| `serve.py` | Serves the game for people to play: the harness's served stack, with bots. |
| `Game.slnx`, `Game.slnLaunch`, `.run/` | The solution, and the run configurations for Visual Studio and Rider. |

**`SharedCode/` is compiled twice**, because the client and server SDKs each carry their own copy of the SDK's core
types, so the base types the game's models derive from are a different .NET type on each side. A file added to
`SharedCode/` is in both builds, and neither build may reference anything the other cannot see.

## The SDK's location

The SDK lives outside the game's code, in `MetaplaySDK`. Three places say where it is, and they must agree:
`MetaplaySDKPath` in `Directory.Build.props`, which the projects resolve the SDK through, `sdkRootDir` and `$schema`
in `metaplay-project.yaml`, read by the `metaplay` CLI and the server image build, and the `Metaplay` folder of
`Game.slnx`. To move the SDK or use another copy, change all three. The image build also needs `buildRootDir` in
`metaplay-project.yaml` to be a folder that holds both the game and the SDK.

## Files a game shares

A game built from the starter project, as Metaplay's Blazor samples are, keeps these files as they are, so a change
to the starter can be brought over:

- **The web client's base:** `WebClientBase/`, `WebClient/WebClient.csproj`, `WebClient/Properties/launchSettings.json`,
  and the empty `WebClient/wwwroot/metaplay-endpoints.json`. This game's `WebClient.csproj` adds to the starter's: it
  compresses the board's packs for the CDN and writes the live update's manifest.
- **The test harness:** `run_e2e.py`, `tools/e2e-stack.slnx`, and in `WebClient.Tests/`: `BrowserGpu.cs`,
  `ClientHealth.cs`, `ClientUnderTest.cs`, `E2EStack.cs`, `GameServerProcess.cs`, `PageTestBase.cs`, `Parallelism.cs`,
  `PlaywrightBrowserInstall.cs` and `playwright.runsettings`, and the tests of `WebClientBase`'s code,
  `QueryParametersTests.cs` and `ReconnectRulesTests.cs`.
- **The tools and the build:** `tools/SerializerGen/`, `SharedCode/SharedCode.Client.csproj`,
  `Backend/Server/Server.csproj`, `Backend/Server/ServerMain.cs`, `Directory.Build.props` and `global.json`.

Other files, such as `e2e.toml`, `tools/GameConfigGen/` and the client's `Program.cs`, started as the starter's and
are now the game's own, as is the rest of the code, described in [`design/`](README.md#design).
