# ClientTesting: test code shared by Megaton's clients

Everything in this folder is **test code**. It is not part of the game: nothing in `SharedCode/` or `ClientCore/`
references it, and a client runs it only when a test asks for it.

It holds the **autoplay scenarios**, which drive a client from outside the game. Most play a client end to end the
way a player does, against a real game server. A scenario is written once, here, and every client runs the same
one, so the clients are held to the same behavior.

| Scenario | What it plays |
|---|---|
| `match` | Press Play and Start now, arm the smallest ready warhead and tap an enemy city until the round is over, and return to the menu from the round's result. With a signal directory, press Play and Start now when the test signals it to, so that the test holds the queue only while the client is queued, and several clients can join one match. |
| `queue` | Press Play, wait in the queue, press Leave queue, and be back on the menu. |
| `reconnect` | Lose the game server on the menu, press Reconnect until the server is back, and reach the menu again. |
| `video` | Show a recorded match one frame at a time and save each frame, for a video at a constant 60 frames a second that is in step with the other clients' ([`docs/video-capture.md`](../docs/video-capture.md)). The client is started on the recording (`megaton-replay`), with no game server. |

## How it fits together

- **A scenario** (`Autoplay/MatchScenario.cs` and its neighbors) is a sequence of steps against `IAutoplayClient`:
  read the client's state, press a button, tap a city, wait, save a screenshot, write a log line. The video scenario
  uses two more: read how many frames the recording has, and show one of them.
- **The state** (`Autoplay/AutoplayState.cs`) is plain values: the screen, the connection, what can be pressed, the
  ready and armed warheads, the cities the globe offers as targets. Every client fills it with
  `AutoplayStateReader`, from the `ClientCore/` objects that decide what its screens show.
- **Each client implements `IAutoplayClient` with its own controls**, in a `Testing/` folder of its own. A press
  goes through the button on the screen and a tap through the globe's input handling, and each fails when the
  control is missing, hidden or disabled. That is what the scenarios test: the state says Play can be pressed, so
  the client's Play button must take the press.
- **The log** (`Autoplay/AutoplayLog.cs`) is how a run reports: lines that start with `[Autoplay] `, ending with one
  `PASSED:` or `FAILED:` line.
- **The tests** are in `WebClient.Tests/` (`AutoplayTests.cs`, `AutoplayReconnectTests.cs`, `VideoCaptureTests.cs`):
  one test case for each scenario and client, and one match with every client in it. They start each client through its
  `ClientLauncher` and read the run's log.

The folder is C# 9 with every `using` stated and nothing a Unity client lacks, like `ClientCore/`, because the Unity
client imports it as source: it is a local Unity package (`package.json`, `ClientTesting.asmdef` and the `.meta`
files), an assembly of its own that only the Unity client's test assembly references. Its .NET project,
`ClientBuild/ClientTesting/`, compiles it as C# 9 with the APIs Unity lacks banned. The files in `Autoplay/` use no
SDK types, so `WebClient.Tests` compiles them in as source.

## The clients

| Client | Where the scenario runs | The client's side |
|---|---|---|
| Web | In the test process, which plays the page through Playwright | `WebClient/Testing/TestStateHook.cs` hands over the state. `WebClient.Tests/Autoplay/WebClientLauncher.cs` presses and taps. |
| Unity | Inside the client, in a development player | `UnityClient/Assets/Code/Testing/AutoplayDriver.cs`, in an assembly of its own. `WebClient.Tests/Autoplay/UnityClientLauncher.cs` starts the player that `E2E_UNITY_CLIENT` names. |

An engine client reads `AutoplayOptions.TryParse` from its command line,
and does nothing without `megaton-autoplay` there:

| Option | Meaning |
|---|---|
| `megaton-autoplay [scenario]` | Play the scenario (`match` when not given), then quit with exit code 0 when it passed and 1 otherwise. |
| `megaton-timeout <seconds>` | Fail the run when it takes longer. |
| `megaton-capture <directory>` | Save a screenshot of each screen on the way. Nothing compares them. The video scenario saves its frames there. |
| `megaton-frames <count>` | In `video`, save only the first frames. |
| `megaton-signals <directory>` | In `match` and `queue`, log the `on-menu` milestone and press Play only once the test has created the file `play` there. In `match`, then log `queued` and press Start now only once the test has created `start-now`, unless the matchmaker seats the player first. |

## Adding a client

1. Implement `IAutoplayClient` in the client, in a `Testing/` folder, with `AutoplayStateReader` for the state. The
   two methods of the video scenario are described in [`docs/video-capture.md`](../docs/video-capture.md).
2. At startup, read `AutoplayOptions.TryParse`. When it returns options, run `AutoplayRunner.RunAsync` once the
   client's screens exist, and quit with the exit code it calls for.
3. Add a `ProcessClientLauncher` for the client to `WebClient.Tests/Autoplay/`, in a file of its own: where the
   client's program is, how it is pointed at the test's game server, and which seat of the showcase recording is
   its own. The scenario tests find it by themselves.

## Running

```bash
dotnet test ClientCore.Tests --filter "FullyQualifiedName~ClientTesting"   # the scenarios on an imitation client
python3 run_e2e.py --filter "FullyQualifiedName~Autoplay"                  # the scenarios on the real clients
python3 run_e2e.py --filter "Name~Match&Name~web"                          # one scenario on one client
E2E_UNITY_CLIENT=<player> python3 tools/run_unity_autoplay.py              # the Unity client's cases, and the mixed match
```

A client that cannot run on the machine, such as an engine client with no engine installed, is skipped. CI sets
`E2E_REQUIRE_CLIENTS` to the clients it has set up, such as `web,godot`, and a listed client that cannot run fails its
tests. `E2E_AUTOPLAY_CAPTURE=1` has each client save its screenshots in the run's output directory.
