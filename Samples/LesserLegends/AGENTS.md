# AGENTS.md

How to develop in this repo. For what the project is see [`README.md`](README.md); for SDK concepts and APIs, use
the Metaplay docs.

This is Lesser Legends, a co-op hex tactics game built from Metaplay's Blazor starter project: a Metaplay game with
a Blazor WebAssembly web client.

## Where to look

[`docs/README.md`](docs/README.md) is the index of all the documentation. Two docs must be read before some changes:

- [`docs/design/ui-style-guide.md`](docs/design/ui-style-guide.md) before changing how the interface looks or making
  art. It names the code and art to copy from.
- [`docs/design/3d-views.md`](docs/design/3d-views.md) before changing `board/` or what the page does when it starts.
  It holds the rendering and load budgets.

## Where code goes

- **`SharedCode/`** (namespace `Game.Logic`) holds only code that both the client and the server run. It runs
  deterministically on both.
- **`Backend/Server/`** (namespace `Game.Server.*`) holds code only the server runs, even when that makes it
  testable only from `Backend/Server.Tests/`.
- **`GameConfigSource/`** holds the designer-tunable values as CSV sheets, one per game config entry.
- **The Metaplay SDK** lives outside the game's code, in `MetaplaySDK`. Do not modify it. To move it or use
  another copy, see [`docs/project-structure.md`](docs/project-structure.md#the-sdks-location).
- **The starter project's shared files** stay as they are: `WebClientBase/`, the browser test harness and its base
  classes, and the serializer generator. [`docs/project-structure.md`](docs/project-structure.md#files-a-game-shares)
  lists them.

## Build & run

Commands run from the project root, the directory holding `metaplay-project.yaml`.

```bash
dotnet build Game.slnx              # build everything: server, web client, tools, tests and the SDK projects

metaplay dev server                 # run the server (add --watch to auto-restart on changes)
metaplay dev botclient -- -MaxBots=4   # run bots that queue, play battles at a person's pace and buy upgrades
metaplay dev botclient -- -MaxBots=50 --BotPlay:MinThink=00:00:00 --BotPlay:MaxThink=00:00:00   # without thinking time, for load

# Serve the game for people to play: the server and web client on free ports with the shipped options, and bots,
# one of which always waits in the co-op queue for a player. It is run_e2e.py's served stack plus the bots.
python3 serve.py                    # prints the URL
python3 serve.py --stop

# Web client
dotnet run   --project WebClient/WebClient.csproj
dotnet watch --project WebClient/WebClient.csproj   # the same, rebuilding and reloading on changes
dotnet build WebClient/WebClient.csproj

# Game config: builds both archives from GameConfigSource/, the server's and the client's built-in one. --dry-run
# builds and validates with nothing written.
dotnet run --project tools/GameConfigGen
dotnet run --project tools/GameConfigGen -- --dry-run
dotnet run --project tools/GameConfigGen -- --print Backend/Server/GameConfig/StaticGameConfig.mpa   # read an archive back

# The 3D board (source in board/) and the page's own scripts (source in WebClient/scripts/)
vp install                          # once, and after pulling changes
vp check                            # format, lint and type-check; must pass with no warnings
vp test                             # unit tests, and a check that the committed builds are up to date
vp run lookdev                      # look test: the board alone, with a sample battle
vp run build:board                  # writes WebClient/wwwroot/board/
vp run build:scripts                # writes WebClient/wwwroot/<script>.js
```

Recording a video of the game is in [`tools/video/README.md`](tools/video/README.md).

## Workflows

- **Keep the main checkout on the default branch, and current.** Never switch it to another branch. Work on any
  other branch happens in a worktree. After a PR merges, run `git pull --ff-only` in the main checkout without
  being asked.
- **Land non-trivial work through a pull request.** Create its branch and worktree before the first edit:
  `git worktree add .worktrees/<branch> -b <branch> <default branch>`, with `.worktrees/` at the repository root.
  A new worktree needs `vp install` before board work. Once a PR lands, remove its worktree and local branch
  without being asked (`git worktree remove`, then `git branch -D`: a squash merge leaves the branch looking
  unmerged to `git branch -d`).
- **Commit each meaningful, validated change as you go**, without being asked.
- **Show visual changes with before/after images in the pull request.** When a change meaningfully alters
  what the board or UI looks like, put screenshots of the same views before and after side by side in
  the description. Capture them from the look test (`vp run lookdev`, with `?plain&still=3` for a stable
  frame). Link committed images pinned to a commit, which also works in a private repository:
  `https://github.com/<owner>/<repo>/blob/<sha>/<path>?raw=true`. Images the repo already has, such as
  `docs/design/images/`, can be linked at the base branch for before and at the branch's commit for after.
  Commit any other images under `.github/pr-images/<branch>/` at the repository root, link them at that commit,
  and delete them in a later commit so they do not land on the base branch. The links keep working, because
  GitHub keeps a pull request's commits.
- **Open the pull request as a draft, and keep it a draft until the work is ready to merge.** It is ready
  when all of these are done, in this order:
  1. The tests pass: the unit suites the change touches, and the E2E suite (`python3 run_e2e.py`).
  2. `/simplify` has run on the change, and its fixes are applied.
  3. `/code-review` has run on the pull request, and its findings are fixed or answered in the pull request.
  4. The tests pass again after those fixes.

  Run these steps without being asked, as soon as the feature works and the draft pull request is open. Do not
  stop to report or wait for approval between them. Report to the user once the pull request is ready, with
  what `/simplify` and `/code-review` found and what was done about it.

## Deploying

Deploy to Metaplay's cloud only when the user asks. The commands are in
[`docs/publishing.md`](docs/publishing.md#deploying-to-the-cloud): the image build and server deploy for a server
change, and the web client publish and deploy for a client change. The store app's are in
[the same doc](docs/publishing.md#building-the-store-app). The `metaplay-devops` skill covers deployments and
failed ones.

The game is set up for the portal project `every-snakes-brush`, with one environment, Develop
(`every-snakes-brush-quickly`). To deploy to another project, the user chooses or creates the project and an
environment at https://portal.metaplay.dev. The project's ID goes in `projectID` in `metaplay-project.yaml` and
`projectId` in `SharedCode/GlobalOptions.cs`, and its name in `projectName` there; keep both stable afterwards.
`metaplay update project-environments` adds the environment to `metaplay-project.yaml`.

## Tests

**Give a feature unit tests and end-to-end tests**, added or updated in the same change that adds or changes
the feature. [`docs/testing.md`](docs/testing.md) describes the layers and how a browser test is written.

- **Shared-code unit tests** (`Backend/SharedCode.Tests/`, NUnit): deterministic game logic. Copy the battle tests
  in `Backend/SharedCode.Tests/Battle/`: they build a battle with `BattleTestHelper` and submit intents through
  the same check-then-publish path the host uses. Read tuned values from the committed config through
  `TestGameConfig`, not from config objects the test builds, and run actions and ticks on a player from
  `PlayerTestHelper`.
- **Server unit tests** (`Backend/Server.Tests/`, NUnit): logic only the server runs. `GuestNamesTests` is the
  example. It starts no server.
- **Config build tests** (`tools/GameConfigGen.Tests/`): the config build and the committed archives.
  `SelfPlayTests`, in the shared-code suite, prints the balance readout that
  [`docs/design/game-config.md`](docs/design/game-config.md#the-balance-readout) records.
- **End-to-end tests** (`WebClient.Tests/`, Playwright): player-visible behavior through the real web client
  against a live server: the feature's UI renders, its action runs, and the model and UI update. Client logic that
  needs no browser gets unit tests in the same project
  ([`docs/testing.md`](docs/testing.md#client-tests-without-a-browser)).

```bash
dotnet test Backend/SharedCode.Tests/SharedCode.Tests.csproj   # unit — run after a shared-code change
dotnet test Backend/Server.Tests/Server.Tests.csproj           # unit — run after a server change, and after a shared-code change it uses
dotnet test tools/GameConfigGen.Tests                           # the config build — run after a sheet or config class change
python3 -m unittest discover -s mobile                          # the store app's scripts — run after changing mobile/

# E2E harness: builds, brings up its own server + web client on free ports, runs the suite, tears it all down. It
# installs its Playwright browser before the first test. Needs Python 3; if `python3` fails (on Windows it can be a
# Microsoft Store stub), use `python`.
python3 run_e2e.py                                                # the whole suite
python3 run_e2e.py --filter "FullyQualifiedName~SessionTests"     # anything after the flags goes to dotnet test
python3 run_e2e.py --trimmed                                      # the published (trimmed) client, as CI runs it

# Or against a hand-started stack on the default ports:
metaplay dev server                                                           # terminal 1
dotnet run --project WebClient/WebClient.csproj                               # terminal 2 → http://localhost:5290
dotnet test WebClient.Tests/WebClient.Tests.csproj                           # terminal 3
```

**Prefer the harness.** It never collides with another stack's ports, so several can run at once. It builds the
checkout it runs in, so run it from a worktree when that checkout's own stack is running by hand.
`python3 run_e2e.py --help` lists the rest.

### Keeping tests fast

Treat a change that makes the E2E suite noticeably slower as a bug, and fix it in the same PR.
[`docs/testing.md`](docs/testing.md#keeping-browser-tests-fast) has the rules for a fast browser test and how to
find what made the suite slower.

**Always favor the faster framework.** Test a behavior in the fastest layer that can prove it: shared-code unit
tests first, then server unit tests, and a browser test last. A browser test proves what only the browser shows:
the UI renders, sends the action and updates. Leave rules, edge cases and long sequences of play to unit tests.

**Prune low-value tests.** Delete a test that only restates data: one that checks a tuned value, a game config
item or a sheet's contents, or that repeats what another test already proves. Such a test fails on every tuning
change and catches no bug. Test the behavior a value drives, not the value.

## Rendering and load budgets

[`docs/design/3d-views.md`](docs/design/3d-views.md#budgets) holds the budgets: the Sea Chart's frame time, script
time, triangles and draw calls, and the load times of the home screen and of a battle. Treat a change that goes over
one as a bug. Give before and after numbers in the pull request, with the machine's load average.

## Gotchas

- **A change to `[MetaSerializable]` types needs only a WebClient rebuild.** The build generates the pre-built
  WASM serializer into `WebClient/obj/`. Nothing is committed.
- **Add an EF Core migration when the database model changes** — on an SDK upgrade, or when adding or
  changing a persisted entity of the game's own — or the server refuses to start:
  `dotnet ef migrations add <Name> --project Backend/Server/Server.csproj` (e.g. `MetaplayRelease<N>` for an SDK
  upgrade).
- **A persisted entity's table comes from the `[Table]` attribute on its persisted class.** Declaring a `DbSet` for
  it in `GameDbContext` as well fails the migration.
- **Give a new or retyped `PlayerModel` member a fresh `[MetaMember]` id.** Reusing an id with a different
  type makes players already stored fail to load. Their session starts crash, and the error appears only in the
  server log.
- **Rebuild the game-config archive after editing a sheet in `GameConfigSource/` or a config class**:
  `dotnet run --project tools/GameConfigGen`. Commit both copies it writes, so offline mode cannot serve an
  older config than the server. `GameConfigBuildTests` fails while they are stale
  ([`docs/design/game-config.md`](docs/design/game-config.md#both-archives-are-committed)).
- **A new `[GameConfigEntry]` needs a CSV file of the same name in `GameConfigSource/`**, or the build fails.
  [`GameConfigSource/README.md`](GameConfigSource/README.md) is how a sheet is written.
- **Edit the page's scripts in `WebClient/scripts/`, not in `wwwroot/`.** The `.js` files next to `index.html` are
  their build. Run `vp run build:scripts` after a change and commit what it writes. `vp test` fails while it is
  stale.
- **Run `vp run build:board` after any change under `board/`, and commit all it writes**, the removed files too.
  The board's art is named by a hash of its content, so a change to a model, a picture or the chart's generator
  renames files under `WebClient/wwwroot/board/assets/`. `vp test` fails while the committed build is stale. Then
  restart a running web client (below).
- **Restart a running web client after building it from elsewhere.** The dev server reads the client's asset list
  once, when it starts, so it cannot serve a client rebuilt underneath it. A build by the running `dotnet watch`
  needs no restart.
- **Stopping `dotnet run` by killing it leaves the app it started running, holding its port.** Free a port by its
  owner (`lsof -ti:5290`) before trusting a run against it. `run_e2e.py` uses free ports and stops what it starts.
- **The test browsers draw WebGL on the GPU where there is one** (`WebClient.Tests/BrowserGpu.cs`), and in software
  otherwise, as on CI. The lite board (`?renderer=lite`) draws at full rate on a GPU and at a low rate in
  software, because at a higher rate the page's main thread waits on frames, which makes every browser test call
  slow. The run's summary prints which it was (`WebGL: ...`). `E2E_SOFTWARE_WEBGL=1` keeps the test browsers in
  software. Read the board through `window.lesserLegendsBoard`, which needs no frame.
- **A headless-browser script of your own draws in software too.** Under WSL2, launch Chromium with
  `--use-angle=gl-egl` and the environment variable `GALLIUM_DRIVER=d3d12` to draw on the GPU, many times faster.
- **Draw the battle screens from `BattleService.Shown`, not from `BattleService.LiveModel`.** The model runs ahead of
  the board while events play back, so a panel drawn from it shows the next round before the board gets there. Read
  the model only to decide what may be sent, and for the controls of the player's own hero while nothing holds input
  (`BattlePresenter.HoldsInput`). A new `BattleEvent` needs a statement in `EventStateTests` of what the
  model shows with it. See
  [`docs/design/battle-client.md`](docs/design/battle-client.md#the-screens-draw-the-battle-as-shown).
- **A store app build belongs to one game server**, the one `mobile/bundle.py` wrote into it. It downloads each
  deployed client at its next start. A client that needs a newer app build follows the version rule
  ([`docs/publishing.md`](docs/publishing.md#the-version-rule)).

## Conventions

- Styles are plain CSS, with no CSS framework. The game's styles go in `WebClient/wwwroot/app.css`. Take colors
  from the theme's CSS variables (`--bg-primary`, `--accent-blue`, ...). See
  [`docs/web-client.md`](docs/web-client.md#styles).
- Lay out screens by [`docs/screen-layout.md`](docs/screen-layout.md): they do not scroll, and the play area takes
  most of the screen.
- Explicit typing; avoid `var`. Iterate dictionaries with tuples: `foreach ((KeyType k, ValueType v) in dict)`.
- Comments describe the code's current behavior — never narrate the change or prior state.
- Prefer Read / Glob / Grep over `cat` / `find` / `grep`; reserve the shell for real commands.

## Design docs

[`docs/design/`](docs/README.md#design) is the living design documentation: the source of truth for what the game
is and how its systems fit together.

- **Keep it current.** Update a doc in the same change that changes the behavior it describes. Add a doc for each
  significant feature, with a row in [`docs/README.md`](docs/README.md).
- **Describe the game as built.** What is planned and not built goes under a doc's "Deferred" heading.
- **Keep it high-level:** what and why, not how. Do not restate code or game-config values.
  [`battle-rules.md`](docs/design/battle-rules.md) is the one doc that states the rules exactly. It names config
  members and points to the sheets instead of copying their values.
- **Give each fact one home.** Link to the doc that owns a topic instead of repeating it.
