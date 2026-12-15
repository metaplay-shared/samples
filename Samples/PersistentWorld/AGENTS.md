# AGENTS.md

How to develop in this repo, for developers and AI coding agents. For what the project is and how to adopt it see
[`README.md`](README.md); for SDK concepts and APIs, use the Metaplay docs. An agent gets them, and how to run, deploy and
debug a Metaplay game, from the Metaplay CLI's agent skills: `metaplay skills try` lists them, and
`metaplay skills install` installs them into the project.

Crops and Clearings is built on the [Blazor starter project](https://github.com/metaplay-shared/blazor-starter-project),
whose [project structure](https://github.com/metaplay-shared/blazor-starter-project/blob/main/docs/project-structure.md) it
follows, and keeps the starter's shared files as they are: `WebClientBase/`, the E2E harness `run_e2e.py`, the browser tests'
`BrowserGpu`, `ClientHealth`, `ClientUnderTest`, `E2EStack`, `GameServerProcess`, `PageTestBase`, `Parallelism` and
`PlaywrightBrowserInstall`, and the serializer generator (`tools/SerializerGen/`).

## Where to look

- [`README.md`](README.md#documentation): the technical docs in `docs/`, one per system (worlds, custody, hidden
  information, the features, bots, config, the dashboard), each with how it works, why, and where its code is. Read the
  one for a system before changing it.
- [`docs/client.md`](docs/client.md): the web client: offline mode, the start query, the frame loop,
  rendering, the client service, connection handling, styles, the clearing's screen layout, and the development and test URL
  parameters.
- [`docs/testing.md`](docs/testing.md): the test layers, the E2E harness and its short timings, how a browser test is
  written, and the test hooks. Each system's own tests are in its doc.

Shared game logic lives in `SharedCode/` (namespace `Game.Logic`) and runs deterministically on both
client and server. `SharedCode/` holds only code that both sides run; code only the server runs lives in
`Backend/Server/` (namespace `Game.Server.*`), even when that makes it testable only from `Backend/Server.Tests/`.
Shared code is compiled once for each side, because the client and server SDKs each carry their
own copy of the SDK's core types: `SharedCode/SharedCode.Client.csproj` builds it for the web client
and `Backend/SharedCode/SharedCode.csproj` for the server. Designer-tunable values live in
`GameConfigSource/` as CSV sheets, one per game config entry. The project builds against the Metaplay SDK
in `MetaplaySDK/`; do not modify it. These say where it is, and they must agree: `MetaplaySDKPath` in the root
`Directory.Build.props`, which every project resolves the SDK and its prebuilt analyzers through; `sdkRootDir` and
`$schema` in `metaplay-project.yaml`, read by the `metaplay` CLI and the server image build, whose context
(`buildRootDir`) must contain the SDK; the `Metaplay` folder of `CropsAndClearings.slnx`; the dashboard's `tsconfig.json`
and `tsconfig.app.json`, which reach the SDK's frontend by a relative path; and the pnpm workspace's `pnpm-workspace.yaml`,
which lists the SDK's frontend packages. To move the SDK or use another copy, change all of them.

## Build & run

Commands below run from the project root, the directory holding `metaplay-project.yaml`.

```bash
dotnet build CropsAndClearings.slnx # build everything: server, web client, tools, tests and the SDK projects

metaplay dev server                 # run the server (add --watch to auto-restart on changes)

# Bots (Backend/BotClient): headless players that play most of the game's features with the world actions the web client
# sends. 3 by default; everything after -- is runtime options for the bot client (BotBehaviour:*, BotBehaviourOptions.cs),
# which it reloads while it runs. docs/bots.md says what they do, the options, and how to change them while they run.
metaplay dev botclient
metaplay dev botclient -- -MaxBots=50 --BotBehaviour:TargetWorldId=World:0000000123

# All of it at once, to play with and look at: the server on the game's own config and timings, its dashboard (served on
# the admin port), the web client and 20 bots aimed at a new world, on free ports through the E2E harness's stack. Prints
# the URLs; Ctrl+C stops everything, or --detach leaves it up for --stop. `--help` lists the rest (--bots, --layout,
# --treasure-every, --walking-only, --trimmed, --test-timings, --bot-option). The bots' BotBehaviour
# options go into tmp/run-local/bot-options.yaml, which the bot client reloads: edit it to change them while they run.
python tools/run-local.py
python tools/run-local.py --stop

# Web client — targets net10.0-browser, which selects the SDK's browser flavor across the graph
dotnet run   --project WebClient/WebClient.csproj
dotnet watch --project WebClient/WebClient.csproj   # the same, rebuilding and reloading on changes
dotnet build WebClient/WebClient.csproj

# LiveOps Dashboard — the game's own, in Backend/Dashboard: the SDK's dashboard plus the worlds pages. Install its
# packages once with `pnpm install`. `metaplay dev dashboard` serves it with hot reload on http://localhost:5551,
# next to a hand-started `metaplay dev server`. `metaplay build dashboard` (or `pnpm build` in Backend/Dashboard) builds it
# into Backend/Dashboard/dist, which a local server serves on its admin port, http://localhost:5550.
metaplay dev dashboard
metaplay build dashboard --skip-install
pnpm --dir Backend/Dashboard typecheck   # also: lint, build

# Game config. Builds the archive from the CSV sheets in GameConfigSource/ and writes both copies: the
# server's StaticGameConfig.mpa and the client's built-in SharedGameConfig.mpa. A validation error fails the
# build: nothing is written and the command exits non-zero — for a parse failure, which throws, for a reference to a
# row that the config doesn't have, which the SDK checks, and for the SDK's own item validators, which only report into
# the build report and would otherwise be written into the archive. --dry-run is the same build with nothing written,
# which is the form to run in CI.
dotnet run --project tools/GameConfigGen
dotnet run --project tools/GameConfigGen -- --dry-run

# Read an archive back, to see what a client is actually being served
dotnet run --project tools/GameConfigGen -- --print Backend/Server/GameConfig/StaticGameConfig.mpa

# Cloud: the server image, and the WebClient to the environment's CDN. The image build's Dockerfile builds the
# dashboard in Backend/Dashboard from source with the pnpm workspace's lockfile, unless Backend/PrebuiltDashboard
# holds a build, which it takes as it is; the image does not contain the WebClient. The webClients entry in
# metaplay-project.yaml says what is uploaded. The publish directory is cleared first: a publish never deletes
# files, so a removed one would otherwise be uploaded again.
metaplay build image
metaplay deploy server <environment> <image>
rm -rf WebClient/bin/Release/net10.0-browser/publish
dotnet publish WebClient -c Release
metaplay deploy webclient <environment>
metaplay deploy webclient <environment> --dry-run   # what would be uploaded, with which headers
```

## Deploying

Deploy only when the user asks. The game's cloud environment is Develop, listed in `metaplay-project.yaml`; the
commands are under [Build & run](#build--run). The server and the web client deploy separately: a server change needs the image build and the server
deploy, a client change the client's publish and deploy, and a change to shared code or the game config both, the
server first.

## Tests

**Give a feature unit tests and end-to-end tests**, added or updated in the same change that adds or changes the
feature:

- **Shared-code unit tests** (`Backend/SharedCode.Tests/`, NUnit) — deterministic game logic: actions,
  model state, `GameTick` / fast-forward, and game-config-driven behavior. Fast; no server needed. The game
  config build itself has its own suite next to its tool (`tools/GameConfigGen.Tests/`, `GameConfigBuildTests`),
  because it reads files outside `Backend/`, which the server image's test stage does not contain.
- **Server unit tests** (`Backend/Server.Tests/`, NUnit) — logic only the server runs, in `Backend/Server/`. Also fast;
  it starts no server. `metaplay test integration` builds and runs it in the server image, like `SharedCode.Tests`, so
  it may use only `Backend/` and `SharedCode/`.
- **End-to-end tests** (`WebClient.Tests/`, Playwright) — player-visible behavior through the real web
  client against a live server: the feature's UI renders, its action runs, and the model + UI update.

Web client logic that needs no browser can get unit tests in `WebClient.Tests/` too, next to the E2E tests, with the
client files compiled in from `WebClient.Tests.csproj`, since the client projects target only the browser.

Start from `PlayerActionTests` (unit) and `HomePageTests` (E2E). **Tests derive their expectations from the config as
it is**, rather than asserting specific config content: counts relative to the initial state, prices and times read
from the config, and items picked by what the config makes them (a seed is an item type with a crop, a garment one with a
clothing slot) when the specific one doesn't matter. The helpers that do it (`TestModels` for unit tests, `E2EConfig` and
`E2EMap` for E2E tests), how a browser test is written (the fixture base
`GamePageTest`, the checks after each test, offline tests, parallel tests and reading client state through
`TestState`) are in [`docs/testing.md`](docs/testing.md), and each system's own tests, the bots' and the dashboard's
included, in its doc in `docs/`.

```bash
dotnet test Backend/SharedCode.Tests/SharedCode.Tests.csproj   # unit — run after a shared-code change
dotnet test Backend/Server.Tests/Server.Tests.csproj           # unit — run after a server change, and after a shared-code change it uses
dotnet test tools/GameConfigGen.Tests                           # the config build — run after a sheet or config class change

# The E2E suite installs its Playwright browser itself before the first test (PlaywrightBrowserInstall); the first run
# downloads it. Its browser settings are WebClient.Tests/playwright.runsettings, which every dotnet test of it applies.

# E2E harness (run_e2e.py, set up by e2e.toml): builds, brings up its own server + web client on free ports, runs the
# suite, tears it all down. Needs Python 3.11 or later, and Node.js and pnpm for the dashboard build; if `python3` fails
# (on Windows it can be a Microsoft Store stub), use `python`.
python3 run_e2e.py                                                # the whole suite
python3 run_e2e.py --filter "FullyQualifiedName~HomePageTests"    # anything after the flags goes to dotnet test
python3 run_e2e.py --trimmed                                      # the published (trimmed) client, as CI runs it
python3 run_e2e.py --serve                                        # leave the stack up and print its URL...
python3 run_e2e.py --stop                                         # ...and stop it
python3 run_e2e.py --output-dir tmp/e2e                           # keep the logs and the suite's output, passed or failed

# Or against a hand-started stack on the default ports:
metaplay dev server                                                           # terminal 1
dotnet run --project WebClient/WebClient.csproj                               # terminal 2 → http://localhost:5290
dotnet test WebClient.Tests/WebClient.Tests.csproj                           # terminal 3

# OfflineModeTests drive ?offline, so against a hand-started stack they need only the web client.
dotnet test WebClient.Tests/WebClient.Tests.csproj --filter "FullyQualifiedName~OfflineModeTests"
```

**The trimmed run is the E2E gate.** Iterate with `python3 run_e2e.py`, whose incremental rebuilds are
faster. Before committing, run `python3 run_e2e.py --trimmed`: it tests the published, trimmed client that
actually ships. It is also a Release build, so checks that only run in Debug don't run there. Run the normal
suite as well only when the trimmed run fails, to tell a trimming problem from an ordinary bug.

**Prefer the harness.** It never collides with another stack's ports (a hand-started one, another
worktree's run, or another project's), so several can run at once. It builds the checkout it runs in, so
run it from a worktree when that checkout's own stack is running by hand. Either way the suite first checks
that the web client answering on the port is the one this tree built, and fails with the reason if not.
`python3 run_e2e.py --help` lists the rest.

**The harness's stack runs on short timings**, so that tests don't wait out what a player waits for: config override
sheets, server options and the client's `?timings=e2e`. A test that depends on a timing reads it rather than restating
it; how each kind is added is in [`docs/testing.md`](docs/testing.md#short-timings).

**Test hooks.** Beyond the overrides above, the client's URL parameters (`?latency=`, `?stall=1`, `?grant=`,
`?timings=e2e`, `?merchantAnywhere=1`, ...) and the `/dev/map` preview are listed in
[`docs/client.md`](docs/client.md#development-and-test-url-parameters), with the page's script hook for a join where
the UI offers none: offline, or from inside a world, which is refused (`JoinWorldFromPage`). The admin API's development
hooks, which make a world or a player fail on purpose (hold a world's check-outs back, remove its row, crash it, refuse
custody's deliveries), are in [`docs/testing.md`](docs/testing.md#test-hooks), with the `ERR` lines each is expected to log.

### Keeping tests fast

Treat a slower test suite as a problem. When a change makes an existing test slower, or adds more run time than its
new tests need, fix that in the same change. A browser test that takes much longer than the others needs a reason,
such as a server wait it has to sit through. Before adding or changing a browser test, read the rules in
[`docs/testing.md`](docs/testing.md#keeping-the-suite-fast).

## Gotchas

- **The LiveOps Dashboard is built from source, and a fresh checkout or worktree has no build.** The game
  has its own dashboard (`Backend/Dashboard`, a package in the pnpm workspace whose `pnpm-workspace.yaml` is at or
  above the project), and a local server serves `Backend/Dashboard/dist`. Without it, the server falls back to a
  prebuilt copy if it finds one: the game's own in `Backend/PrebuiltDashboard`, which doesn't follow the sources, or
  the SDK's, which has no worlds pages; otherwise to a "not found" page. The E2E harness installs the packages and
  builds it on every run (`metaplay build dashboard`). By hand, run `pnpm install` once, then `metaplay dev dashboard` for
  development or `metaplay build dashboard --skip-install` for the server to serve; restart the server after a
  build. A build lags behind its sources and the SDK's frontend packages until rebuilt.
- **A new dashboard dependency changes the pnpm workspace's `pnpm-lock.yaml`.** Run `pnpm install` and commit the
  lockfile with the change: the image build installs with `--frozen-lockfile`.
- **Build the WebClient after changing it.** Its `net10.0-browser` target framework is what gives the SDK
  the right transport and compiles out runtime codegen; publish output lands under
  `bin/<config>/net10.0-browser/`. See [`docs/client.md`](docs/client.md).
- **A server action that changes the player's checksummed state is a `PlayerSynchronizedServerAction`, enqueued with the SDK's
  `EnqueueServerAction`** whether or not there is a session, so its effect on the server's model lands later: a round trip
  later with a session, once the actor has handled the current message without one; a save before an answer holds it queued.
  One that would do harm run twice (custody's) does nothing unless the player's custody is still the one it was queued for: the SDK can
  run a queued action again when it takes up a clone of the model mid-actor. The game has no unsynchronized server action
  (`ServerActionChecksumTests` fails on one): `ExecuteServerActionImmediately`, which runs one, may change only `[ServerOnly]`
  or `[NoChecksum]` state; anything else fails sessions with a checksum mismatch, but only on a slow connection, which
  `?latency=<ms>` on the client's URL simulates (`SlowConnectionTests`), and where the server's consistency checks are on
  (bots on a local server, a player in Debug Mode) it is logged as an `Illegal state modification` in the server's log.
- **An actor handles one message at a time, and an `await` in its handler holds its mailbox.** While a handler awaits a
  database query, a save or an `EntityAskAsync`, no other message runs on the actor, so what the handler read before the
  `await` is still current after it. Work queued with `EnqueueOnActorContext` or `ScheduleExecuteOnActorContext` runs the same
  way once it starts. The cost is that the actor answers nothing else while it waits, and two actors that wait on asks to each
  other are stuck until an ask times out. Work that mustn't hold the mailbox goes through `ContinueTaskOnActorContext`, whose
  callback runs later as a message of its own, as custody's deliveries do. Such a callback, and queued work as it starts, checks
  again what it relies on, because other messages may have changed it in between.
- **The WebClient build generates the pre-built WASM serializer** (mono-wasm cannot generate one at runtime):
  it runs `tools/SerializerGen` into `WebClient/obj/`, so a change to `[MetaSerializable]` types needs only a
  WebClient rebuild. Nothing is committed.
- **A player's belongings are the world's to change while the player is in it** (custody,
  [`docs/custody.md`](docs/custody.md)). An in-world feature is a world client action on the belongings in custody, written
  as [`docs/hidden-information.md`](docs/hidden-information.md#writing-a-world-action) says: it implements
  `IBelongingsInCustodyAction`, decides the part in custody only where its copy of the world knows it, leaves to
  `AugmentOnServer` what only the server can decide, and is tested on the server's copy, the owner's and another client's,
  with their checksums compared. A change to custody's deliveries keeps [the four rules](docs/custody.md#the-four-rules):
  the giver saves before it delivers, the receiver saves before it answers, a failed save crashes the actor, and the ask
  never holds the actor's mailbox. `CustodyDeliveryTests` (E2E) drives the deliveries and their failures.
- **Add an EF Core migration when the database model changes** — on an SDK upgrade, or when adding or
  changing a persisted entity of the game's own, such as the world — or the server refuses to start:
  `dotnet ef migrations add <Name> --project Backend/Server/Server.csproj` (e.g. `MetaplayRelease<N>` for an SDK
  upgrade).
- **Rebuild the game-config archive after editing a sheet in `GameConfigSource/` or a config class**:
  `dotnet run --project tools/GameConfigGen`. Commit both copies it writes, so offline mode cannot serve an
  older config than the server. The archives are not byte-reproducible — each build stamps its own version
  hash — so what holds them to the sheets is `GameConfigBuildTests`, which compares the committed archives
  against a fresh build item by item (both halves of the static archive), not a file diff. On a merge conflict in the
  archives, rebuild them from the merged sheets rather than merging them.
- **A new `[GameConfigEntry]` needs a CSV file of the same name in `GameConfigSource/`**, or the build fails
  from inside that entry's own build step. [`GameConfigSource/README.md`](GameConfigSource/README.md) is how
  a sheet is written; the build tool and `tools/GameConfigGen.Tests/` both name the missing file instead.
- **Restart a running web client after building it from elsewhere.** The dev server reads the client's asset list
  once, when it starts, so it cannot serve a client rebuilt underneath it. A build by the running `dotnet watch`
  needs no restart.
- **Stopping `dotnet run` by killing it leaves the app it started running, holding its port.** Free a port by its
  owner (`Get-NetTCPConnection -LocalPort 5290` on Windows, `lsof -ti:5290` elsewhere) before trusting a run against
  it. `run_e2e.py` uses free ports and stops what it starts.
- **A persisted entity's table comes from the `[Table]` attribute on its persisted class** (`PersistedWorld`'s
  `[Table("Worlds")]`). Declaring a `DbSet` for it in `GameDbContext` as well fails the migration.
- **Give a new or retyped `PlayerModel` or `WorldModel` member a fresh `[MetaMember]` id, unless the change resets the
  databases** (raise `Database:MasterVersion` in `Backend/Server/Config/Options.base.yaml`). Reusing an id with a different
  type makes the players or worlds already stored fail to load, and the error appears only in the server log.

## Conventions

- A shared place is a **world** in code, config, technical docs, tests and the LiveOps Dashboard's UI text, which is
  for developers and operators rather than players (`WorldModel`, `WorldActor`, `WorldView`, the dashboard's Worlds
  pages, ...). "Clearing" is the player-facing name, and it appears only in the web client's player-facing text, in the
  game's title "Crops and Clearings", and in code or comments that are specific to the clearing theme, such as the
  obstacle tile's description ("the wooded mountainside around the clearing") and the art pack `GameAssets/Clearing/`
  (`loadClearingArt`), which is the clearing theme's art.
- Styles are plain CSS, with no CSS framework. The game's styles go in `WebClient/wwwroot/app.css` (and a file per
  in-world feature in `wwwroot/css/`), as classes of the game's own; `WebClientBase/wwwroot/css/app-base.css` is the starter
  project's base, kept as it is, which the game's files override where the light theme needs it. Take colours from the
  theme's CSS variables (`--bg-primary`, `--accent-blue`, ...). See [`docs/client.md`](docs/client.md#styles).
- Explicit typing; avoid `var`. Iterate dictionaries with tuples: `foreach ((KeyType k, ValueType v) in dict)`.
- **A reference from one game config item to another is a `MetaConfigId<TInfo>`**, such as a crop's produce or a garment's
  slot, and code resolves it with `GetItem(config)`. The config build checks that each names an item the config has, so the
  game writes no existence checks for them. A library keyed by another library's id (the starter kit, the crops, the
  merchant's prices) has the key member itself as the `MetaConfigId`, with `ConfigKey` reading its id. References kept in
  model state (`PlayerModel`, `WorldModel`, actions, messages) stay string ids (`ItemTypeId`, `ClothingSlotId`, ...), since
  that state moves between configs.
- Comments describe the code's current behavior — never narrate the change or prior state.
- Prefer Read / Glob / Grep over `cat` / `find` / `grep`; reserve the shell for real commands.

## Docs

The technical docs in `docs/` say how each system works; [`docs/README.md`](docs/README.md) is how they are written.
Update a system's doc in the same change that changes the system.
