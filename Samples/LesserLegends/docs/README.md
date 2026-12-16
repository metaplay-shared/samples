# Documentation

The index of the project's documentation. [`AGENTS.md`](../AGENTS.md#design-docs) has the rules for keeping it
current.

| Where | What it holds |
|---|---|
| [`README.md`](../README.md) | What the game is, and how to run it. |
| [`AGENTS.md`](../AGENTS.md) | How to work in the repo: the commands, the workflow, the test policy, common mistakes and conventions. |
| `docs/` | Guides to the project: its structure, the web client's platform, testing and publishing. |
| `docs/design/` | The game: its design, its rules and how each of its systems works. |

## Architecture

The project is a [Metaplay SDK](https://metaplay.io) game with a Blazor WebAssembly client.

- **Shared logic** (`SharedCode/`, namespace `Game.Logic`) runs the same way on the client and the server. It holds
  the battle model and its rules, the sidekick policy, the player model and its actions, and the config classes.
- **The server** (`Backend/Server/`) hosts the player actor (one per account, persisted), the battle actor (one per
  battle, in memory only), and three single services: the matchmaker, which pairs players, the Sea Chart, in memory
  only, which every session holds, and the guest handover sweeper, which deletes expired handover codes.
- **The web client** (`WebClient/` on `WebClientBase/`) shows the player's account and attaches to the battle the
  server seats the player in. Its 3D views are a WebGL module built from `board/`.
- **The bot client** (`Backend/BotClient/`) plays the game against a server, at a person's pace so a server looks
  inhabited, or at full speed for load tests.

Every battle runs on the server. A client sends what its player wants to do, and the server decides.

## Guides

| Doc | Read it for |
|---|---|
| [`project-structure.md`](project-structure.md) | The projects and folders, and the files a game shares with Metaplay's Blazor starter project. |
| [`web-client.md`](web-client.md) | The client's platform every screen builds on: the browser build, offline mode, rendering, connection handling and styles. |
| [`screen-layout.md`](screen-layout.md) | How a screen is laid out: a fixed frame, nothing moves, where it scrolls. |
| [`testing.md`](testing.md) | The test layers, the browser test harness, and how a browser test is written and kept fast. |
| [`publishing.md`](publishing.md) | The published client, deploying, the LAN, installing as an app, and building the store app. |
| [`../GameConfigSource/README.md`](../GameConfigSource/README.md) | How a config sheet is written: the cell notations, card steps and island maps. |
| [`../WebClient/README.md`](../WebClient/README.md) | The commands for running, building and publishing the web client. |
| [`../Backend/Server/Config/README.md`](../Backend/Server/Config/README.md) | The server's runtime options files and which environment each applies to. |
| [`../tools/video/README.md`](../tools/video/README.md) | Recording a video of the game at a constant frame rate. |

## Design

**The game**

| Doc | Read it for |
|---|---|
| [`game-design.md`](design/game-design.md) | What the game is, as built: the battle, heroes, cards, Deeds, enemies, scoring and progression. Start here. |
| [`battle-rules.md`](design/battle-rules.md) | The battle rules, exactly. |
| [`roguelite-design.md`](design/roguelite-design.md) | The long-term design, with multi-battle runs. Not built. |
| [`visual-identity.md`](design/visual-identity.md) | The world, the tone and the look, in 2D and on the 3D board. |
| [`ui-style-guide.md`](design/ui-style-guide.md) | How to build interface and art in that look. Read before changing how the interface looks or making art. |

**The systems**

| Doc | Read it for |
|---|---|
| [`battle-entity.md`](design/battle-entity.md) | The battle entity: phases, intents, deadlines, seats, presence and result delivery. |
| [`matchmaking.md`](design/matchmaking.md) | How a player gets into a battle and back into it: the queue, the sidekick fallback and the battle pointer. |
| [`player-progression.md`](design/player-progression.md) | The player model, its actions, and how a battle result reaches it. |
| [`game-config.md`](design/game-config.md) | Why the config is structured as it is, validation, publishing, and the balance readout. |
| [`sea-chart.md`](design/sea-chart.md) | The Sea Chart: every online player and running battle, shown to all clients. |
| [`pings-and-signals.md`](design/pings-and-signals.md) | Pings, the partner's pointer and the partner's raised card, relayed outside the battle's model. |

**The client**

| Doc | Read it for |
|---|---|
| [`screens.md`](design/screens.md) | What each screen shows the player, and why. |
| [`battle-client.md`](design/battle-client.md) | How the client attaches to a battle, plays its events back and takes input. |
| [`3d-views.md`](design/3d-views.md) | The 3D module: its build, the format it is given, the shared renderer, and the rendering and load budgets. |
| [`input.md`](design/input.md) | Mouse, touch and keyboard: reading before acting, and the camera. |
| [`installed-web-app.md`](design/installed-web-app.md) | The web app installed on a home screen, and how a guest is carried into it. |
| [`store-app.md`](design/store-app.md) | The store app, a wrapper around the web client, and its live update. |
