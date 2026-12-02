# Megaton

*A friendly little apocalypse.*

A [Metaplay SDK](https://metaplay.io) sample: a real-time, four-nation free-for-all of tongue-in-cheek nuclear
brinkmanship on a stylized 3D globe.

Megaton is a multi-engine sample. Blazor and Unity are its first two engines: a Blazor WebAssembly client that runs in
the browser, and a Unity client for Windows and Android. Players on either client play in the same matches. Both
clients build on the same game logic (`SharedCode/`) and the same engine-neutral client code (`ClientCore/`), and each
draws the game with its own engine.

> [!NOTE]
> **Built with AI.** The code, tests and docs were produced with AI tools, directed by a Metaplay engineer.

<p align="center">
  <img src=".github/screenshots/1-menu.jpg" alt="The main menu over the rotating globe" width="215">
  <img src=".github/screenshots/4-armed.jpg" alt="A match with a warhead armed and enemy cities marked as targets" width="215">
</p>

## The game

Each round seats four nations. Warheads of four sizes charge up on their own, and the player chooses which one to
fire, at whose city, and when. A missile flies for a fixed time, so the whole table sees every launch coming. The last
nation with anyone left alive wins, the most populous survivor wins when the clock runs out, and if everyone burns,
everyone loses. CPU nations fill the seats no player takes, so a single player can start a full round.

## What the sample shows

- **One game on several engines.** The web client (Blazor) and the Unity client play in the same matches. The game
  logic (`SharedCode/`) and the client code that decides what each screen and the globe show (`ClientCore/`) are
  written once, and each client draws the game with its own engine. The end-to-end tests play the same scenarios on
  every client (`ClientTesting/`).
- **A multiplayer entity per match,** which every participant runs in step with the server.
- **A matchmaker.** A server-wide singleton entity that holds the queue, forms a match after a short wait at most,
  and fills the empty seats with CPU nations. See [`docs/design/matchmaking.md`](docs/design/matchmaking.md).
- **Deterministic match logic shared by client and server.** The rules and the CPU nations in `SharedCode/Match/`
  run identically on both sides. See [`docs/design/match.md`](docs/design/match.md).
- **Client actions on a multiplayer entity.** A launch is a client action that the server validates and then runs
  for every participant.
- **A 3D globe in each engine.** The web client draws it with three.js from declarative scene snapshots, and the
  Unity client with the Universal Render Pipeline. Both read the same offline bake of the world geometry. See
  [`docs/design/presentation.md`](docs/design/presentation.md).

[`docs/protocol.md`](docs/protocol.md) lists the SDK rules the matchmaker, the matches and the player actor are built on,
with the code that depends on each. Read it before copying a part of the sample into a game.

## Layout

The sample is built on the [Blazor starter project](https://github.com/metaplay-shared/blazor-starter-project).
The project structure, the web client's base (`WebClientBase/`), the browser test harness and the tools come from
the starter project ([project structure](https://github.com/metaplay-shared/blazor-starter-project/blob/main/docs/project-structure.md)).
These parts are Megaton's own:

| Path | What it holds |
|---|---|
| `SharedCode/Match/` | The match rules, shared by client and server. |
| `SharedCode/Player/` | The player model: identity, and the match the player is in. |
| `SharedCode/Matchmaking/` | The session messages for queueing, leaving and Start now, the server's answers, and the clients' tracking of both. |
| `Backend/Server/Match/`, `Backend/Server/Matchmaking/` | The match and matchmaker entity actors, the matchmaking rules and timings, and the messages between them and the player. |
| `Backend/Server/Player/` | Queueing, match assignment, and rejoining a match in a new session. |
| `ClientCore/` | The client code every engine's client shares: which screen shows and its texts, what the globe shows and when it gets a new scene, the match screen's rules, the matchmaking flow, and the engine clients' session loop. [`AGENTS.md`](AGENTS.md) lists what each part decides. |
| `ClientAssets/` | The files every engine's client draws with: the baked globe (`Globe/`), the logo (`Images/`), the display font, Lilita One, with its license (`Fonts/`), and the recorded match for videos (`Replays/`). |
| `ClientBuild/` | The .NET projects that build `SharedCode/` and `ClientCore/` for a client. |
| `WebClient/` | The menu, the match-finding dialog, the match view and the globe. See [`WebClient/README.md`](WebClient/README.md). |
| `UnityClient/` | The same game as a Unity client for Windows and Android. See [`UnityClient/README.md`](UnityClient/README.md). |
| `WebClient/wwwroot/lib/three/` | three.js 0.161.0 and the addons the renderer uses (MIT license in that folder). |
| `tools/GlobeBake/` | The offline bake of the globe in `ClientAssets/Globe/`. |
| `tools/MatchScript/` | The scripted match in `ClientAssets/Replays/`, which the clients play back to capture videos. |

## Build & run

```bash
metaplay dev server                                  # the game server
dotnet run --project WebClient/WebClient.csproj      # the web client, on http://localhost:5290
metaplay dev botclient                               # load-test bots that queue and play matches
```

To run the Unity client, open `UnityClient/` in Unity 6000.7.0b10 and follow [`UnityClient/README.md`](UnityClient/README.md).

Open a client and press **Play**. A match starts within 10 seconds, or at once with **Start now**. The tests and
the other development commands are in [`AGENTS.md`](AGENTS.md).

## Known limits

- **Matches and the queue live in memory.** Both are ephemeral entities, so a deploy or a lost server node ends the
  rounds in progress and empties the queue.
- **One matchmaker for the whole cluster.** Every Play goes through the same singleton entity, which becomes a
  matchmaking bottleneck at scale.
- **Anyone is matched with anyone.** The matchmaker has no skill rating and no regions.
- **Every participant receives the whole match state.** Nothing in a match can be hidden from a modified client.
- **The match tuning is code, not game config.** Round length, warhead sizes and charge times are constants in
  `SharedCode/Match/MatchModel.cs`.
- **Offline mode reaches the main menu only.** The matchmaker and the match are server entities.

## License

Copyright Metaplay. Megaton is licensed under the Apache License 2.0, see [`LICENSE`](LICENSE). The Metaplay SDK it
builds on is licensed separately, under the Metaplay SDK License. three.js, in `WebClient/wwwroot/lib/three/`, keeps
its own MIT license. The Lilita One font, in `ClientAssets/Fonts/`, and the Inter font, in `UnityClient/Assets/UI/Fonts/`, keep
their own SIL Open Font License.
