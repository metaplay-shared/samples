# Lesser Legends

A two-player co-op hex tactics game in the style of Gloomhaven, built on the [Metaplay](https://metaplay.io) SDK
with a Blazor WebAssembly web client.

Two heroes fight waves of bandits on a small island for a fixed number of rounds. Each round both heroes play
their cards at the same time, and then the enemies act. Felled enemies score, and the waves grow each round. The score
pays Renown, which levels the hero, and felled bandits drop gold. Levels and gold together pay for card upgrades. A player without a
partner plays with a CPU sidekick. Every battle runs on the server.

[`docs/design/game-design.md`](docs/design/game-design.md) describes the game, and [`docs/README.md`](docs/README.md)
lists all the documentation.

## Prerequisites

- .NET SDK 10.0 or newer, Python 3 (for the browser test harness) and the
  [Metaplay CLI](https://github.com/metaplay/cli).
- Node with Vite+ (`vp`), only to rebuild the 3D board and the page's scripts. Their builds are committed.

## Run it

From this directory, each in its own terminal:

```bash
metaplay dev server
dotnet run --project WebClient/WebClient.csproj      # or `dotnet watch`, to rebuild the client on changes
```

Then open http://localhost:5290. To play a co-op battle alone, open a private window, which is a second player,
and have both ask for a partner before the first one's wait runs out (`Matchmaking:FillWait`).

To serve the game for people to play, run `python3 serve.py`. It starts the server and the web client on free
ports, prints the URL, and runs bots, one of which always waits for a partner. `python3 serve.py --stop` stops
it.

In Rider, the **Server + Client** configuration under `.run/` starts both. In Visual Studio, so does the
**Server + Client** launch profile in `Game.slnLaunch`, once multi-project launch profiles are enabled.

## Change it and test it

[`AGENTS.md`](AGENTS.md) has every command: building, the game config, the 3D board and the test suites. The rules
are in `SharedCode/Battle/`, the numbers and content in the CSV sheets of `GameConfigSource/`, and the 3D board in
`board/`. [`docs/project-structure.md`](docs/project-structure.md) lists the rest.

```bash
dotnet test Backend/SharedCode.Tests/SharedCode.Tests.csproj   # the rules, as unit tests
python3 run_e2e.py                                              # browser tests against a server it starts itself
```
