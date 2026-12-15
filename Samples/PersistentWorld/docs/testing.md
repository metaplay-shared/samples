# Testing

The test layers, the E2E harness, how a browser test is written, keeping the suite fast, and the admin API's test hooks. The
commands are in [`AGENTS.md`](../AGENTS.md#tests). Each system's own tests are described in its doc, under "Tests", such as
[`custody.md`](custody.md#tests), [`bots.md`](bots.md#tests) and [`dashboard.md`](dashboard.md#tests).

## Test layers

| Layer | Project | Needs |
|---|---|---|
| Shared-code unit tests | `Backend/SharedCode.Tests/` | Nothing |
| Server unit tests | `Backend/Server.Tests/` | Nothing; it starts no server |
| Game config build tests | `tools/GameConfigGen.Tests/` | The sheets, the committed archives and the art pack's manifest |
| Client tests without a browser | `WebClient.Tests/` | Nothing |
| Browser tests (Playwright) | `WebClient.Tests/` | A browser, the web client, and a game server for most tests |

- **Shared-code unit tests** test deterministic game logic: actions, model state, `GameTick` and fast-forward, and
  game-config-driven behavior. Start from `PlayerActionTests`, with its helpers for loading the config and driving a
  model.
- **Server unit tests** test logic only the server runs, in `Backend/Server/`. The project references `Server.csproj`
  and compiles in `SetupFixture`, `TestModels` and `LayoutQueries` from `SharedCode.Tests/`, and adds to `TestModels`
  the helpers that act as the player's actor (`TestModels.PlayerActor.cs`).
- **The game config build** has its own suite next to its tool (`GameConfigBuildTests`), because it reads files outside
  `Backend/` (the sheets, the client's archive, the art pack's manifest).
- **Browser tests** test player-visible behavior through the real web client against a live server: the feature's UI
  renders, its action runs, and the model and the UI update. Start from `HomePageTests`. The same suite tests the bot
  client ([`bots.md`](bots.md#tests)) and the dashboard's worlds pages ([`dashboard.md`](dashboard.md#tests)).

`metaplay test integration` builds and runs the shared-code and server unit tests in the server image, so they may use
only `Backend/` and `SharedCode/`.

## Client tests without a browser

The client projects target only the browser, so `WebClient.Tests.csproj` compiles the client files a test needs in
(`<Compile Include="..\WebClient\...">`), against the server's build of the shared code (`Backend/SharedCode`), which runs on
plain .NET. Such tests, `GameScreenChooserTests` and `WorldDrawingTimeTests` among them, need no server and run with the
rest of the suite. A file compiled in this way is also there for the browser tests to read from: the E2E tests of the notes
over the map (`MapNotesViewTests`) take their cap, durations and source names from `MapNotes`.

## Expectations from the config

**Tests derive their expectations from the config as it is**, rather than asserting specific config content: counts
relative to the initial state (initial + 1 after granting one, not "is 1"), prices and times read from the config (a
sale pays price × count, a crop is ripe after its grow time), and items picked by what the config makes them when the
specific one doesn't matter (a seed is an item type with a crop, a garment one with a clothing slot); display names and
icons are read from the config when a text assertion needs them. Rules about content belong in the config build's
validation, not in tests. The helpers:

- **Unit** — `TestModels.Config`, and pickers by role: `SeedTypes`, `ProduceTypes`, `GarmentTypes`, `Coin`,
  `Seed`/`OtherSeed`, `ProduceOf(seed)`, `Garment`/`GarmentFor(slot)` (a slot by its permanent id: `Slot(id)`, `HeadSlot`,
  `TopSlot`, ...), `Shovel`, `SellableProduce`, `SecondHandProduce`, `BuyableSeed`. The layout by position:
  `ShippedLayoutId`/`ShippedLayout`, `Allotment(world, n)` for a label, `OpenGroundNextTo`. For a rule at another value or
  on another map,
  `ConfigWithGlobal(change)`/`ConfigWith(change, layouts)`/`ConfigWithMerchantPrices(change, rows)`/`ConfigWithProps(props)`
  copy the config, and `ParseMap(id, rows)` draws a map from strings (`OpenField` is a small open one); a test that
  depends on terrain uses one of those rather than the shipped layout.
- **E2E** — `E2EConfig` loads the archive the server under test booted from (the harness's variant, whose path it reads
  from `E2E_SERVER_ARGS`; the committed one against a hand-started stack) as the game loads it: `Global`, names, icons
  and category names (`CategoryName`), the categories in the merchant's order (`ItemCategoriesInOrder`), `SeedTypes`,
  `ProduceTypes` and `GarmentTypes`, the starter kit (`StarterCoins`, `StarterHeld`,
  `StarterWorn(slot)`, `StarterSeed` — the quickest to ripen — and `StarterSeeds`), the clothing slots
  (`ClothingSlotsInOrder`, `HeadSlot`, ..., `SlotOf(garment)`), crops, prices, `SellableProduce`, `SecondHandProduce`,
  `AlwaysSold`, `Shovel`. `E2EMap` (from `player.WorldMapAsync()`, `E2EConfig.MapOfWorldAsync(id)` or `E2EConfig.FirstMap`) finds the places on a
  layout: `Spawn`, `Merchant` (its footprint's top-left tile), `MerchantCentre` and its `MerchantUseTile`,
  `OpenGroundNear(tile, distance)`, and each allotment (`NearestAllotment`, an `E2EAllotment`) with its `Label`,
  `NumTiles`, `SignTile`, a `Stand` tile on it, the open ground `Beside` it that offers it, and one `FurtherOff`; the
  `NearestBigProp` drawn over several tiles, with the tiles `InFrontOf` and `Behind` it (its art and footprint from
  `E2EConfig.Prop(id)`). `GamePlayer.WalkFarAsync(tile)` walks anywhere along the game's own route, tapping the
  farthest route tile in view each time; `WalkToAllotmentAsync`/`BuyNearestAllotmentAsync` go to the nearest allotment.
  `TapTileAsync` and `TapStackAsync` aim from the camera the map publishes, first waiting out its easing to a sheet that
  opened or closed (`WaitForCameraEasedAsync`), which a test that aims a tap itself does too.
  `E2EArtPack.CropSprite` says which art pack sprite a crop is drawn with, and `E2EMapRenderer` reads the map renderer's
  zoom limits and background colour from `world-map.js`.

## The E2E harness

`run_e2e.py` runs the browser tests against a game server and a web client of their own. It is the starter project's
harness, which every Blazor sample carries as it is, and `e2e.toml` next to it says how this game's stack is built and
started:

- Before the build it runs `e2e.toml`'s `prebuild` commands: they build the stack's own variant of the game config
  ([below](#short-timings)), and the game's LiveOps Dashboard with `metaplay build dashboard`, which installs its pnpm
  packages first, so a fresh checkout needs no `pnpm install` by hand. The dashboard build needs Node.js and pnpm.
- One build of `tools/e2e-stack.slnx` then builds the server, the client, the test project and the bot client. It
  starts the server with a fresh database and the client, on free ports, runs the suite, and stops both.
- Free ports keep a run clear of any other stack, such as one started by hand on the default ports. It builds the
  checkout it runs in, so run it from a worktree when that checkout's own stack is running by hand.
- The tests find the stack through `E2E_*` environment variables, which `WebClient.Tests/E2EStack.cs` reads, and
  `ServerUnderTest.cs` for the server's runtime options and its TCP port. With none set, the suite tests a hand-started
  stack on the default ports. A fixture that needs a game server of its own, to stop or restart it, starts one with
  `GameServerProcess`.
- The harness limits how many runs are active on one host at once, and sizes the NUnit worker count from the host's
  cores and the number of active runs (`E2E_TEST_WORKERS` overrides it): a cold WebAssembly boot starved of CPU fails to
  start.
- When no test has started or finished for as long as `--test-timeout` says, the harness stops the run as hung and names
  the tests still running. `--test-timeout 0` turns that off.
- `--trimmed` publishes the client and serves the published files, so the tests run against the trimmed client that
  players get. CI runs this mode.
- `--serve` leaves the stack running and prints its URL; `--stop` stops it. `--plain-server` starts the server on the
  game's own config and timings, without the stack's short ones ([below](#short-timings)), and `--output-dir` keeps the
  logs and the suite's output, passed or failed. The harness names its log directory to the tests (`E2E_OUTPUT_DIR`),
  and the bot clients that the tests start write their logs there too.
- The server's direct UDP transport is off on this stack (`e2e.toml`'s `args`), so that the bots' world traffic takes
  the path a browser's does.

`python3 run_e2e.py --help` documents the options, the environment variables and `e2e.toml`'s format; from PowerShell,
run `python run_e2e.py`.

**The trimmed run is the E2E gate.** Iterate with the normal run, whose incremental rebuilds are faster. Before
committing, run `python3 run_e2e.py --trimmed`: it tests the published, trimmed client that actually ships. It is also a
Release build, so checks that only run in Debug don't run there. Run the normal suite as well only when the trimmed
run fails, to tell a trimming problem from an ordinary bug.

### Short timings

The harness's stack runs on short timings, so that tests don't wait out what a player waits for. Tests prove
behaviour ("it ripens", "the bubble goes"), not the real values. There are three kinds of override, and each applies
only to the harness's stack or to the pages the suite opens:

- **Game config** (anything the client and the server must agree on: grow times, the trade confirm pause, ...): override
  sheets in `GameConfigSource/E2EOverrides/`, named after the sheet they change, holding its key column and just the
  columns they change, one row per key. `tools/GameConfigGen --overrides` lays them over the real sheets, refusing a
  sheet, column or row the sheets don't have. The harness builds that variant before its build (`prebuild` in
  `e2e.toml`, into `tmp/e2e-config/`), and boots its server from it with one of its server test arguments
  (`--BuiltinGameConfig:Path=` in `testArgs`, like the server timings below), and clients receive it from the server.
  The committed archives, offline mode and `GameConfigBuildTests`' comparison keep the real values. To add one, add the
  row (or the sheet) and have the test read the value with `E2EConfig` rather than restating it.
- **Server timings** (session linger, world list refresh, how long an empty world lingers): runtime options the harness passes
  on its server's command line (`testArgs` in `e2e.toml`), and names to the tests in `E2E_SERVER_ARGS`, one `--Name=value`
  per line, where a test that waits one out reads its length (`ServerUnderTest.SessionLinger`). A new one is a member of
  `Backend/Server/GameTimingOptions.cs`, with the game's value as its default, and an entry in `testArgs`. How often
  a world sends its ticks to its players (`GameTimings:WorldTickIntervalWithClients`) is left at the game's value, so the
  suite sees a world's updates as players do: a test that needs the world's time to have moved on waits for what it shows,
  not for a tick.
- **Client-only timings** (the chat bubble's time, the idle flush interval):
  `WebClient/Services/ClientTimings.cs`, whose short values apply when the page URL has `?timings=e2e`, which
  `GamePageTest.ClientUrl` adds to every page. A new one is a property there, and its short value mirrored in
  `WebClient.Tests/E2ETimings.cs` for a test that depends on it. Notes keep their real durations: Playwright's
  assertions poll up to a second apart, so a note much shorter could come and go unseen.

A hand-started stack has only the client's short timings; the suite passes there too, more slowly.

## Writing a browser test

A browser fixture derives from `WebClient.Tests/GamePageTest.cs`, or from `MultiplayerPageTest.cs` for a test with
several players:

- **Addresses.** Open pages with `ClientUrl(route, query)`, which carries the client's short timings and the query
  that points the client at the harness's game server. The client reads that query only when it starts, so a reload
  after in-app navigation goes to a `ClientUrl` again.
- **Checks around the tests.** Once per run, `ClientUnderTest` checks that the web client answering is the one built
  from this working tree. After a test (`ClientHealth`), a passing test fails if Blazor's error bar showed on a page it
  opened (the client threw and stopped rendering; Blazor also shows the bar on any write to `Console.Error`, so the client
  logs with `Console.WriteLine`), or if the debug check of belongings in custody found a page's private copy differing from the
  world's (the console's `TestState.CustodyDriftLog` lines, which count a page that reloaded too). Such a drift also ends the
  client's session, but a test whose assertions ran before that would pass without this check. A failing test
  prints what the pages' clients logged: console errors and warnings, page errors and failed requests, as `[client]`
  lines. The players from `NewPlayerAsync` are checked too; pass a page the test opens of its own through `Watch`, and
  call `ExpectErrorBarAsync` for a client that is meant to stop. A fixture closes what it opened in
  `CloseAfterTestAsync`: a `[TearDown]` of its own would run first and close the pages before they are checked.
- **Offline mode.** A test of offline mode opens `OfflineUrl` and calls `ExpectNoGameServerConnections`, which fails it
  if the page connects to the harness's game server, whose ports its URL carries too.
- **Client state.** To check client state the player doesn't see (how many times the client entered a world, or the world
  the session is taking the player back into), don't add it to the page: add a property to `WebClient/Testing/TestState.cs`,
  set it in `PageHooks.TryGetTestState` (`WebClient/Services/PageHooks.cs`), and read it with `TestStateAsync` or wait for it
  with `ExpectTestStateAsync`.
- **Browser settings.** A fixture that needs none of the above, such as a dashboard test's, derives from `PageTestBase`
  instead, which gives every fixture's browser the same launch options: on the GPU where there is one (`BrowserGpu`),
  unless `E2E_SOFTWARE_WEBGL=1` keeps it in software. A test that launches a browser of its own starts from
  `LaunchOptionsAsync()`, as `CloudHostingTests` does.
- **Locators.** Prefer role and text locators. For a value with no accessible role, add a `data-testid`, as on the
  player name on the start screen.
- **Shared helpers.** What several tests do has one home, rather than a copy in each fixture: `GamePlayer` for what a
  player does and sees (`WaitForInventoryInCustodyAsync`, the screens recorded), `AdminApi` for the server's state
  (`WaitForMirrorAsync`, `WaitForInventoryAtHomeAsync`, `UniqueWorldName`) and its test hooks, `GamePageTest.WaitUntilAsync`
  for any other condition to poll, `MultiplayerPageTest` for two players in one world (`TwoPlayersInAWorldAsync`), and
  `DashboardPage` for the dashboard tests' timeout and buttons.

The tests run in parallel, including the tests of one fixture, each on its own fixture instance and browser context,
so each test has its own player (`WebClient.Tests/Parallelism.cs`). Keep shared state static and read-only, and make
a `[OneTimeSetUp]` static. A direct `dotnet test` runs as many workers as `Parallelism.cs`'s `LevelOfParallelism` says; the
harness passes its own count.

`PlaywrightBrowserInstall` installs the browser this version of Playwright needs before the first test, so a fresh
checkout needs no install step; the first run downloads it. `WebClient.Tests/playwright.runsettings` holds the browser
settings, which every `dotnet test` of the project applies.

`WebClient.Tests/CloudHostingTests.cs` serves the client under a cloud host name and checks that it connects to the
server its endpoints file names, and only to that ([`client.md`](client.md#running-it)).

## Keeping the suite fast

- **Use a browser test only for behavior that needs the UI.** Put rules, edge cases and long sequences of play in
  unit tests.
- **Delete a test that only restates data**, such as a tuned value or a config item, or that repeats what another
  test proves.
- **Wait on state, never a fixed time.** `ExpectTestStateAsync`, `WaitUntilAsync` and Playwright's `Expect(...)` retry
  until the condition holds. To prove that something does not happen, wait for a state change that comes after the
  point where it would have happened, then check. Use a fixed wait only when no such state change exists.
- **Check several client values with one `ExpectTestStateAsync`** whose condition covers them all. Each separate read
  is a round trip to the page.
- **Set up state without playing to it.** Give a player items with `?grant=`, and make worlds and mail, or make
  something fail, through `AdminApi`. Click through a screen only in the test of that screen.
- **Never depend on another test's player or on test order.** The tests run in parallel.
- **Lock only the step that uses a server resource tests cannot share.** Hold a `static SemaphoreSlim(1, 1)` around
  that step, and release it in a `finally`. `[NonParallelizable]` would stop every other test for the whole test; it is
  for a test that changes what every other test runs on, as `WorldConfigRestartTests` does by publishing a config.
- **Shorten a wait that a test has to sit through**, with one of the [short timings](#short-timings). Keep the
  shortened wait longer than the time a test needs, on a loaded machine, for the steps it performs during the wait.
- **Fix a test that passes only on a rerun.** Neither the harness nor CI retries a failed test.

To find what made the suite slower:

1. Run `python3 run_e2e.py --logger "trx;LogFileName=e2e.trx" --results-directory <dir>`, and read each test's
   `duration` in `<dir>/e2e.trx`. Do the same on the main branch. Other load on the machine slows every test, so look
   for the tests that slowed more than the rest, not at the total.
2. Run a slowed test alone with `--filter`. If it is as slow alone, the cost is in its own steps. If not, it is
   competing with other tests.
3. Fix the cause, measure again, and report both sets of durations with the change.

## Test hooks

Some of what a test needs to see happens only when something goes wrong: a world that can't give a player's belongings back, a
delivery that doesn't arrive, an actor that crashes. The admin API has development hooks that make these happen on purpose, so that
an E2E test can check what the player sees and that nothing is lost. The endpoints are in
[`WorldDevelopmentController.cs`](../Backend/Server/AdminApi/Controllers/WorldDevelopmentController.cs) and
[`PlayerDevelopmentController.cs`](../Backend/Server/AdminApi/Controllers/PlayerDevelopmentController.cs), and the actors' side in
[`WorldActor.Dev.cs`](../Backend/Server/World/WorldActor.Dev.cs) and [`PlayerActor.Dev.cs`](../Backend/Server/Player/PlayerActor.Dev.cs).
The tests call them through `WebClient.Tests/AdminApi.cs` (`HoldCheckOutsAsync`, `RefuseCheckInsAsync`, `RefuseCheckOutsAsync`,
`RemoveWorldRowAsync`, `CrashWorldAsync`, `CrashPlayerAsync`, and a `Get…Async` for each hook that has a state to read).

What they share:

- **Development features only.** Each is refused with 403 where the runtime option `Environment:EnableDevelopmentFeatures` is
  false. The controller checks it, and the actor checks it again. The option is on in local and development environments.
- **Permissions.** The world's hooks take `api.worlds.development`, the player's `api.players.development`; both default to the
  GameAdmin role, which a local server lets every request in as ([`dashboard.md`](dashboard.md#permissions)).
- **They start the actor.** Each asks the world's or the player's actor, which starts it if it isn't running. An unknown world gives
  404, and a refusal from the actor gives 409 with its reason.
- **State on the actor.** A hold or a refusal count lives on the running actor and is never saved, so it ends when the actor
  stops. To stay in force while a test sets up the rest, it keeps the actor running (a wakelock), for a few minutes at most
  (`WorldActor.CheckOutHoldMaxAwake`, `CheckInRefusalMaxDuration`, `PlayerActor.CheckOutRefusalMaxDuration`).
- **Log lines.** Each hook logs what it does as a warning, and so does each check-out it holds back and each delivery it
  refuses; most of these lines say "for testing". Row removal and the crashes also cause `ERR` lines, which are expected; they
  are described with each below.

The other hooks are elsewhere: the client's URL parameters (`?latency=`, `?stall=1`, `?grant=`, `?timings=e2e`, ...), the
`/dev/map` preview and the page's script hook for a join where the UI offers none (`JoinWorldFromPage`) are in
[`client.md`](client.md#development-and-test-url-parameters), and the short timings [above](#short-timings).

| Hook | Endpoint | Stands in for | Used by |
| --- | --- | --- | --- |
| [Check-out hold](#check-out-hold) | `POST`/`GET /api/worlds/{id}/development/checkOutHold` | A world that can't start, so doesn't give belongings back | `LeavingTests`, `RejoinTests`, `CustodyTests`, `CustodyDeliveryTests` |
| [Check-in refusal](#check-in-and-check-out-refusals) | `POST`/`GET /api/worlds/{id}/development/checkInRefusal` | A world that can't be reached | `CustodyDeliveryTests`, `CustodyTests` |
| [Check-out refusal](#check-in-and-check-out-refusals) | `POST`/`GET /api/players/{id}/development/checkOutRefusal` | A player's actor that can't be reached | `CustodyDeliveryTests` |
| [Row removal](#row-removal) | `POST /api/worlds/{id}/development/removeRow` | A world whose database row is gone | `LeavingTests`, `RejoinTests` |
| [World crash](#crashes) | `POST /api/worlds/{id}/development/crash` | A world's actor that fails | `WorldCrashTests`, `CustodyDeliveryTests` |
| [Player crash](#crashes) | `POST /api/players/{id}/development/crash` | A player's actor that fails | `CustodyDeliveryTests`, `ConnectionOverlayTests` |

### Check-out hold

`POST` with `{"hold":true}` holds the world's check-outs back, and `{"hold":false}` lets them go; a missing body gives 400. While
they are held, the world gives no one's belongings back, however it is asked to: a session ending, a player's actor asking, or its
own periodic retries. That is what a world that can't start does, so a test can see what its players see: the leaving screen, with
no time limit, while the world and the player's actor keep trying ([`custody.md`](custody.md)). Letting go gives back at once the
belongings of every player who has neither a session nor a place in the world.

Both `POST` and `GET` answer `{"isHeld":…, "numHeldBack":…}`: whether the check-outs are held, and how many times since the hold
began the world would have checked a player out. A hold asked for while the world is stopping gives 409 "The world is stopping. Try
again."

### Check-in and check-out refusals

`POST` with `{"count":N}` makes the receiver refuse the next N deliveries to it: the world's check-ins, or the player's actor's
check-outs. A count below 0 gives 400; a new request replaces the earlier one, and `{"count":0}` ends it. Both `POST` and `GET`
answer `{"remaining":…, "numRefused":…}`: how many more it will refuse, and how many it has refused since the request.

A refused delivery throws `InvalidEntityAsk` before the receiver decides anything, so it fails at the giver as one to an actor that
can't be reached would. It fails at once, though, rather than after the ask's timeout. The giver delivers again at its next periodic
retry, within custody's retry interval (`CustodyRules.RetryIntervalSeconds`), which the harness doesn't shorten. So a test refuses
as few deliveries as it needs, usually one, and waits with `GamePlayer.CustodyRetryTimeoutMs`. The giver logs each failure as a
warning ("Delivering … failed, will retry").

### Row removal

`POST` removes the world's database row, as if someone deleted it by hand, along with the players' belongings that it has in
custody. Only an operator's release can then bring those home ([`dashboard.md`](dashboard.md#releasing-a-players-belongings)). The
world holds its check-outs back from that moment, so it gives nothing back on its way out, and then stops and deletes its row
(`RequestShutdownAndEntityDeletion`). The request answers `{"numInCustody":…}` once the row is gone; if the row is still there
after `WorldDevelopmentController.RemoveRowTimeout`, it gives 504. While any player has a session in the world, a character there
or one still waiting for its check-in, it gives 409.

**Expected `ERR` lines.** Afterwards, the actor of each player whose belongings went with the row keeps poking the world
for them (`InternalCheckOutPoke`): as the actor starts, as a session starts, and at each of custody's retries while it
runs, until a release. Each poke tries to start the world, which fails because its row is missing (the SDK's
`PersistedEntityDatabaseEntryMissingException`), and the SDK logs the failure as an `ERR` line.

### Crashes

The world's `POST .../crash` answers `{"numPlayers":…, "numInCustody":…}`, how many players have sessions in it and whose belongings it
has in custody, and then throws from work queued on the actor (`EnqueueOnActorContext`), which crashes it. The player's
`POST .../crash` answers 204 and crashes the player's actor the same way. Either actor stops with no final save, and its next
start, at the next message for it, is from its last save. Whatever it did since that save is lost.

The sessions in a crashed world end with an internal error. The client waits for the player, and reconnecting takes them back in:
the world restarts and checks out everything it had in custody. A crashed player's session ends too, and the client shows
"Disconnected". The shard logs each crash as an `ERR` line, which is expected.

## See also

- [`custody.md`](custody.md): the deliveries that the test hooks make fail, and custody's tests.
- [`client.md`](client.md#development-and-test-url-parameters): the client's URL parameters for development and tests.
- [`dashboard.md`](dashboard.md#permissions): the permissions that the test hooks take.
