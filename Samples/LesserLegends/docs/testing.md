# Testing

The test layers, the browser test harness, and how a browser test is written and kept fast. The commands, and the
policy on what to test where, are in [`AGENTS.md`](../AGENTS.md#tests).

## Test layers

| Layer | Project | Needs |
|---|---|---|
| Shared-code unit tests | `Backend/SharedCode.Tests/` | Nothing |
| Server unit tests | `Backend/Server.Tests/` | Nothing; it starts no server |
| Game config build tests | `tools/GameConfigGen.Tests/` | The sheets and the committed archives |
| Client tests without a browser | `WebClient.Tests/` | Nothing |
| Board and page script unit tests (Vitest, `vp test`) | `board/**/*.test.ts`, `WebClient/scripts/*.test.ts` | Node |
| Store app script tests | `mobile/` | Python |
| Browser tests (Playwright) | `WebClient.Tests/` | A browser, the web client, and a game server for most tests |

`metaplay test integration` builds and runs the shared-code and server unit tests in the server image, so they may
use only `Backend/` and `SharedCode/`. The config build tests read `GameConfigSource/`, which the image does not
contain, so they live next to their tool. `Server.Tests` references `Server.csproj` and compiles in `SetupFixture`
from `SharedCode.Tests/`.

## Client tests without a browser

The client projects target only the browser, so `WebClient.Tests.csproj` compiles the client files a test needs in
(`<Compile Include="..\WebClient\...">`) and references the SDK's `Metaplay.Client`, which also builds for plain
.NET. Such tests need no server and run with the rest of the suite.

A test of client code that runs on a battle, such as the presenter or the battle screen's `BattleHud`, builds one with
the shared-code tests' `BattleTestHelper`, compiled in, on the client's built-in game config (`ClientGameConfig`). Such
tests go in the `WebClient.Tests.Battle` namespace, whose `BattleUnitSetUp` sets up the SDK's core with a serializer
generated for the game's types, once per run and only for a run that includes them. Generating it is slow only when
the game's serializable types have changed since the last build. Async client code runs on
`ManualPlayback`, which runs it on the test's thread and ends each delay when the test says.

## The E2E harness

`run_e2e.py`, configured by `e2e.toml`, runs the browser tests against a game server and a web client of their own.
`python3 run_e2e.py --help` documents the options, `e2e.toml` and the environment variables. The tests
read two more: `E2E_SOFTWARE_WEBGL=1` keeps the test browsers drawing in software, and `E2E_SHOTS_DIR` names a
directory where the tests that call `ShotAsync` save screenshots.

- **One build, then a fresh stack.** One build of `tools/e2e-stack.slnx` builds the server, the client and the test
  project. The harness starts the server with a fresh database and the client, on free ports, runs the test phases
  `e2e.toml` lists, and stops both.
- **Free ports** keep a run clear of a stack on the default ports and of other checkouts' runs. Runs from one
  checkout share build output, so concurrent runs belong in different checkouts.
- **The tests find the stack** through `E2E_*` environment variables, which `WebClient.Tests/E2EStack.cs` reads.
  Once per run, `ClientUnderTest` checks that the web client answering is the one built from this working tree, and
  fails with the reason if not.
- **Load.** The harness limits how many runs are active on one host, and sizes the NUnit worker count from the
  host's cores and the number of active runs: a cold WebAssembly boot starved of CPU fails to start.
- **A hung run.** When no test has started or finished for a while (`--test-timeout`), the harness stops the run
  and names the tests still running.
- **Server options.** The `[server]` table of `e2e.toml` can set server options for the tests (`testArgs`), such as
  shorter waits, and list the only options they may set (`testArgsAllowed`).
- **`--trimmed`** publishes the client and serves the published files, so the tests run against the trimmed client
  that players get ([`publishing.md`](publishing.md#the-published-client)). CI runs this mode.

The test browsers draw WebGL on the GPU where there is one, and otherwise in software
([`AGENTS.md`](../AGENTS.md#gotchas)).

## Writing a browser test

A browser fixture derives from `WebClient.Tests/GamePageTest.cs`. The game's fixtures derive from
`LegendsPageTest`, which adds the game's addresses.

- **Addresses.** Open pages with `ClientUrl(route, query)`. It carries the query that points the client at the
  harness's game server, `?renderer=lite`, because every frame drawn in software holds up the page, and
  `?chart=off`, because building the Sea Chart costs a page seconds of work. `LegendsPageTest.GameUrl`
  adds a fast `?speed=` and `?transition=0`, so no test waits out an animation, and `ChartUrl` is the same with the
  chart, for a test of it ([`web-client.md`](web-client.md#the-start-query)). The client reads the query only when
  it starts, so a reload after in-app navigation goes to a `ClientUrl` again.
- **Checks around the tests.** After a test, a passing test fails if Blazor's error bar showed on a page it opened,
  and a failing test prints what the pages' clients logged. Pass a page the test opens besides `Page` through
  `Watch`, so it is checked too.
- **Client state.** To check state that a test can't see on screen, don't add it to the UI: add a property to
  `WebClient/Testing/TestState.cs`, set it in `TestStateHook.Get`, and read it with `TestStateAsync` or wait for it
  with `ExpectTestStateAsync`. `TestState` reports the battle model's own phase, not the one the screen shows,
  because the tests coordinate with the host.
- **Locators.** Prefer role and text locators. For a value with no accessible role, add a `data-testid`.
- **Scripts on the page.** Evaluate a script with `ReadPageAsync`, or `RunOnPageAsync` when it returns nothing.
  Both fail the test if the page does not answer within `PageReadLimit`, or within the limit a script that waits
  passes. Playwright's own evaluation methods have no limit, so a frozen page would hold the run until the harness
  stops it, and the build refuses them (`WebClient.Tests/BannedSymbols.txt`).
- **The screen fits.** Call `ExpectScreenFitsAsync` from each screen's test
  ([`screen-layout.md`](screen-layout.md#checking-the-fit)).
- **Offline mode.** A test of offline mode calls `ExpectNoGameServerConnections`.
- **A server of the test's own.** A fixture that restarts or stops the game server, or needs runtime options no
  other test may have, starts a `GameServerProcess` in `[OneTimeSetUp]` and disposes it in `[OneTimeTearDown]`. It
  listens on free ports, and while it runs `ClientUrl` points pages at it. Mark the fixture `[NonParallelizable]`,
  so no other test opens a page meanwhile.
- **No game.** A fixture that needs none of the above derives from `PageTestBase`, which gives every fixture's
  browser the same launch options.

**The tests run in parallel**, including the tests of one fixture, each on its own fixture instance and browser
context, so each test has its own player (`WebClient.Tests/Parallelism.cs`). Keep shared state static and
read-only, and make a `[OneTimeSetUp]` static.

`WebClient.Tests/CloudHostingTests.cs` serves the client under a cloud host name and checks that it connects to the
server its endpoints file names, and only to that
([`publishing.md`](publishing.md#how-the-client-finds-its-game-server)).

## Keeping browser tests fast

- **Wait on state** (`ExpectTestStateAsync`, `Expect(...)`), never on a fixed sleep.
- **Shorten a server window for the suite** in `e2e.toml` (`testArgs`). Keep it longer than the waits a test makes
  inside it, so a slow step fails as a timeout.
- **Give a test a server resource of its own** where the server allows it, as each co-op test searches in a lane of
  the queue of its own (`?lane=`, `CoopLane` in `WebClient.Tests/CoopTests.cs`). Where it does not, lock only the step
  that shares the resource, as `CoopQueue` there does for the Sea Chart's flare, which names the longest waiter of
  any lane. Do not mark a whole test `[NonParallelizable]`: nothing else runs alongside it.
- **Pass `Polled`** (`LegendsPageTest`) to `WaitForFunctionAsync`. Its default polls on animation frames, which
  the lite board slows down.
- **Read state in one call, not many.** Each Playwright call is a round trip to the page.

**When the suite gets slower, measure before changing anything:**

1. Get each test's duration: add `--logger "trx;LogFileName=e2e.trx" --results-directory <dir>` to
   `python3 run_e2e.py`. Compare against a run on the base branch. Other work on the machine slows every test, so
   compare tests against each other, not only totals.
2. Run the slow test alone (`--filter`). If it is slow alone too, the cost is in its steps, not contention.
3. Time a trivial call mid-test, such as `ReadPageAsync<int>(page, "() => 1")`. More than a few milliseconds means
   the page's main thread is busy. A CPU profile (CDP `Profiler.start`) shows whether it is JavaScript or native
   work, which is mostly drawing.
4. Fix the cause, then run the whole suite again and give before and after numbers in the PR.
