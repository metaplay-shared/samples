# Crops and Clearings

Crops and Clearings is a sample game for the [Metaplay SDK](https://metaplay.io): a cozy multiplayer real-time farming game in
persistent shared worlds, with a client that runs in the browser as a Blazor WebAssembly app.

Players join a world (thematically, a *clearing* surrounded by forest), walk around it as a character that everyone else there sees, buy an
allotment of land, and grow crops on it. Other features include player-to-player trading, chat, and hunting for hidden treasures. There can be any number of worlds, and players can join and leave them as they please.

This is a toy game made for demonstrating the technical implementation of the features using the Metaplay SDK. Its features and content are kept deliberately simple.

> [!NOTE]
> **Built with AI.** The code, tests, docs and art were produced with AI tools (Claude Code, OpenAI Codex image generation),
> directed and reviewed by a Metaplay engineer, with the review focused on the shared game logic and the Metaplay SDK
> integration.

**Play it in your browser:** a deployment of this sample runs at
<https://pink-flowers-read-quickly-assets.p2-eu.metaplay.dev/>. No install or account setup is needed.

## Persistent worlds on Metaplay

Metaplay has the building blocks for implementing persistent multiplayer entities. Players can join them, run actions on them, and see the results of each other's actions in real time. All of this is server-validated with game-specific rules. Each part of an entity's state can be either shared between all participants, per-player secret, or server-only secret. Shared logic is often written just once in C#, and that same code is used on both the server and client.

While the Metaplay SDK also has a ready-made Guilds feature that is a kind of persistent entity with many players, that is not used in this game. The persistent worlds are different enough to warrant their own implementation:

- A player can join and leave different worlds, and can own allotments in each.
- When a player joins a world, the player's inventory and other belongings are transferred, under the hood, to the world entity's "custody". This allows the player's belongings to be operated on easily within just the world entity, which is important because such operations are expected to be frequent: dropping and picking up items, trading, and so on.

The same shape suits any game where players meet in a shared, lasting place and spend what they own there: social
hubs, town builders, shared farms.

## Features

The sample's notable features are:

- **Real-time persistent worlds** that players create, find, join and leave, each a persisted multiplayer entity ([`worlds.md`](docs/worlds.md)).
- **A player's belongings move into a world entity and back** with a "custody" mechanism. Each of the game's features runs entirely within a world's context, with no additional state synchronization between player and world entities ([`custody.md`](docs/custody.md)).
- **Players as characters on a map**, with movement smoothed on the client ([`presence-and-movement.md`](docs/presence-and-movement.md)).
- **Players own land in a shared world**: worlds contain allotments that players can buy and sell with in-game coins
  ([`allotments.md`](docs/allotments.md)).
- **World state progression over time**: players' planted crops keep growing over time, even when players are not present
  ([`crops.md`](docs/crops.md)).
- **Player inventory** used in many in-world actions ([`inventory-and-outfit.md`](docs/inventory-and-outfit.md)).
- **A player's belongings are hidden from others** despite the otherwise shared world, until the player for example drops an item and makes it part of the visible state ([`hidden-information.md`](docs/hidden-information.md)).
- **All-or-nothing trading between two players**, with the world as the trusted middle
  ([`trading.md`](docs/trading.md)).
- **Merchant NPC** per world that players buy from and sell to ([`merchant.md`](docs/merchant.md)).
- **Server-only hidden state**, revealing only the desired parts to clients: a buried treasure
  ([`treasure.md`](docs/treasure.md)).
- **In-world chat**, with a server-side hook for validating messages ([`chat.md`](docs/chat.md)).
- **Economy and map layouts as config data** ([`content-and-config-updates.md`](docs/content-and-config-updates.md)).
- **Custom parts in the LiveOps Dashboard**: worlds pages, a live map of a world, and player cards for a player's belongings
  ([`dashboard.md`](docs/dashboard.md)).
- **A Metaplay client in the browser** with Blazor WebAssembly, laid out for a phone ([`client.md`](docs/client.md)).
- **Tests**: shared actions checked on every copy of the world, and end-to-end browser tests against a real server,
  with failure cases tested with dedicated hooks ([`testing.md`](docs/testing.md)).
- **Bot clients** that exercise most of the game's features over the real protocol, for smoke and load testing
  ([`bots.md`](docs/bots.md)).

## Prerequisites

- The .NET SDK 10.0.100 or a later feature band (`global.json`).
- The [Metaplay CLI](https://github.com/metaplay/cli), for `metaplay dev server` and the dashboard and bot commands.
- Node.js and pnpm, to work on the LiveOps Dashboard, and for the test harness, which builds it.
- Python 3.11 or later, for running the full setup locally (`tools/run-local.py`) and the test harness (`run_e2e.py`).

## Run it

### One-command helper

`python tools/run-local.py` runs all of the parts needed to try the game locally: builds and starts the server, its LiveOps Dashboard, and the web client. It also creates one initial world and runs 20 bots by default.

The script chooses free ports for the various components, so it doesn't clash with other instances of the game. It prints the web client's and LiveOps Dashboard's URLs that you can open in your browser. Ctrl+C stops the system.

```bash
python tools/run-local.py                                   # 20 bots in "Bot Meadow"; Ctrl+C stops it all
python tools/run-local.py --bots 49 --layout Hollow         # create a world with a specific layout
python tools/run-local.py --help                            # for more options
```

### The separate components

The different parts can also be run separately.

Run these from this directory, each in its own terminal:

```bash
metaplay dev server
dotnet run --project WebClient/WebClient.csproj
```

Then open <http://localhost:5290>.

In Rider, the **Server + Client** configuration under `.run/` starts both. In Visual Studio, so does the
**Server + Client** launch profile in `CropsAndClearings.slnLaunch`, once multi-project launch profiles are enabled (Tools >
Options > Preview Features).

**The LiveOps Dashboard**, with the game's worlds pages, is on <http://localhost:5550> while the game server runs, served
from the prebuilt copy in `Backend/PrebuiltDashboard/`. To work on it, run `pnpm install` once, then `metaplay dev dashboard`
(hot reload on <http://localhost:5551>) or `metaplay build dashboard --skip-install` (then served on 5550 once the server
restarts). See [`dashboard.md`](docs/dashboard.md).

**The bot client**, `metaplay dev botclient`, starts three bots against a running server; use `-- -MaxBots=50` to control the number of bots.
See [`bots.md`](docs/bots.md) for more information.

The sample is built on the [Blazor starter project](https://github.com/metaplay-shared/blazor-starter-project): its project
structure, the web client's base (`WebClientBase/`), the browser tests' base classes and the serializer generator are the
starter project's.

## Documentation

| Doc | Covers | Metaplay features shown |
|---|---|---|
| [`worlds.md`](docs/worlds.md) | Creating, finding, joining and leaving worlds; the world entity's lifecycle | Persisted multiplayer entities, a game database table, sessions and entity associations |
| [`custody.md`](docs/custody.md) | Belongings moving between a player and a world: deliveries, retries, crashes | Entity asks, synchronized server actions, `ContinueTaskOnActorContext`, explicit saves to the database |
| [`presence-and-movement.md`](docs/presence-and-movement.md) | Characters on the map, movement, smoothing, visualizing brief disconnects | World timeline, client listeners |
| [`allotments.md`](docs/allotments.md) | Land ownership | World actions |
| [`crops.md`](docs/crops.md) | Crops that grow over time | World actions, time in shared logic |
| [`inventory-and-outfit.md`](docs/inventory-and-outfit.md) | The inventory, clothes, items on the ground | Player and world actions |
| [`hidden-information.md`](docs/hidden-information.md) | What other players can't see, and how shared actions handle it | Per-client copies of a model, server-augmented actions |
| [`trading.md`](docs/trading.md) | Trades between players | Server-augmented world actions |
| [`merchant.md`](docs/merchant.md) | Trades with the merchant | World actions |
| [`treasure.md`](docs/treasure.md) | A secret on the server, only derived data exposed to clients | `ServerOnly` state, action members, and config |
| [`chat.md`](docs/chat.md) | World chat and its filtering hook | World actions decided on the server |
| [`bots.md`](docs/bots.md) | The bot client: behavior, options | The bot client, runtime options |
| [`content-and-config-updates.md`](docs/content-and-config-updates.md) | Content as data, and worlds taking a new config | Game config libraries, build-time validation, config publishing |
| [`dashboard.md`](docs/dashboard.md) | The game's LiveOps Dashboard pages and admin API | Dashboard extensions, admin API controllers, audit log events |
| [`client.md`](docs/client.md) | The Blazor client: rendering, connection handling | `Metaplay.Client` on `net10.0-browser` |
| [`testing.md`](docs/testing.md) | Unit and browser tests, the E2E harness, and the test hooks | Running actions without a server |

To work on the code, read [`AGENTS.md`](AGENTS.md): building, running, testing and deploying, the common mistakes, and the
conventions. [`GameConfigSource/README.md`](GameConfigSource/README.md) is how a config sheet is written, and
[`GameAssets/Clearing/README.md`](GameAssets/Clearing/README.md) describes the art assets and how they are made and processed.

### Where to look in the code

- **The world**: `SharedCode/World/WorldModel.cs`, the base classes of its actions in `SharedCode/World/WorldActions.cs`
  (`WorldClientAction`, `WorldServerAction`), and its actor, `Backend/Server/World/WorldActor.cs`, which also holds its
  database row (`PersistedWorld`), with the row's queries and the world list in `WorldDatabase.cs` and `WorldList.cs`.
- **Custody**: `SharedCode/Custody/`, `Backend/Server/Player/PlayerActor.Custody.cs` and
  `Backend/Server/World/WorldActor.Custody.cs`.
- **The features**: one folder each in `SharedCode/`: `Allotments/`, `Farming/`, `Items/`, `Appearance/`, `Trading/`,
  `Merchant/`, `Treasure/`, `Chat/`, `Mail/`.
- **The web client**: `WebClient/Services/WorldClient.cs` (the world as the client sees it), the home page
  `WebClient/Components/Pages/Home.razor`, and the map's renderer, `WebClient/wwwroot/js/world-map.js`, on the starter
  project's `WebClientBase/`.
- **The bots**: `Backend/BotClient/`, with their errands in `BotErrandRunner.cs`.
- **The LiveOps Dashboard**: `Backend/Dashboard/src/` and the admin API in `Backend/Server/AdminApi/`.

## Known limits

Consider these before copying a part of the sample into a game.

- **Worlds of a limited size**: each world is of a modest size, has limits on how many items it may contain on the ground, and only admits a limited number of players at a time (`MaxPlayersPerWorld`, currently configured as 50). This limits the scaling concerns: each world's state can be easily saved as one serialized blob, and every action within a world can be broadcast to every player in it. While it's likely safe to still increase the current limits without changing the implementation, a different architecture would be warranted for much larger-scale, MMO-style worlds.
- **Moderation is minimal.** The chat has a hook for plugging in a validation filter, but this sample's implementation is only a dummy that allows everything. A real game would want proper content filtering. Also, the only player moderation tool is the Metaplay SDK's player banning feature. Player names are not validated beyond some simple rules. ([`chat.md`](docs/chat.md)).
- **LiveOps management practices are not thoroughly designed.** Removing an item from the config is not well-supported, as it will raise concerns about existing persisted state that may contain the item. Live-updating the game config is supported by the worlds, but they simply kick online players out in order to update. ([`content-and-config-updates.md`](docs/content-and-config-updates.md)).
- **Worlds are created manually.** Worlds are created manually in the LiveOps Dashboard, and on local and development servers players can create them too. A real game would design a sensible way of creating worlds, perhaps automatically based on player count.
- **Worlds exist forever.** After a world has been created, it is never removed, even if nobody's been in it in a long time. A real game might want to clean up inactive worlds after some time.

## License

Copyright Metaplay. Crops and Clearings is licensed under the [Apache License 2.0](LICENSE). The Metaplay SDK it builds
on, including its dashboard packages, is licensed separately, under the Metaplay SDK License. Third-party fonts keep their
own licenses, which are next to them.
