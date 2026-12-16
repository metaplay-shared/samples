<!-- This file is auto-generated from Samples/PUBLIC_README.md.tmpl and Samples/metadata.yaml in the Metaplay SDK repository. Do not modify it manually. -->

# Metaplay Samples

This repository contains sample projects for using the Metaplay SDK.

For a full list of all Metaplay samples and their descriptions, see the [Sample Projects](https://docs.metaplay.io/introduction/sample-projects-overview.html) page in the documentation.

## Prerequisites

This repository stores images and other binaries with [Git LFS](https://git-lfs.com/). Install it before cloning (`git lfs install`), or the binaries check out as small pointer files. Downloading the repository as a ZIP from GitHub includes the real files.

To run the samples, you'll need the Metaplay SDK and the tools to build the server and the client:

1. Create an account in the [Metaplay Developer Portal](https://portal.metaplay.dev/).

2. Install the [Metaplay CLI](https://github.com/metaplay/cli).

3. Download the Metaplay SDK into the sample's directory using the CLI:

   ```shell
   Samples/<Sample>$ metaplay init sdk --sdk-version=39
   ```

4. Install the [.NET SDK](https://dotnet.microsoft.com/download), version 10. It builds and runs the server, and the clients of the browser projects.

5. Install the client tools:

    * **Unity projects**
        * You need [Unity Editor](https://unity.com/download) to run the client.
    * **Browser projects**:
        * No Unity engine is needed.
        * Clients are written in C# with Blazor WebAssembly and run entirely in the browser, connecting to the server over WebSocket.

## Running

1. Start the sample's server:

    ```shell
    Samples/<Sample>$ metaplay dev server
    ```

2. Open its LiveOps Dashboard at [http://localhost:5550](http://localhost:5550).

3. Run the client:

    * **Unity projects**:
        * Open the sample's Unity project in Unity: `Samples/<Sample>`, or the subfolder that the sample's README names, such as `Samples/Megaton/UnityClient`.
        * Open Unity menu **Metaplay** → **Environment Configs**, and set **Active environment** to **localhost** to ensure the client connects to the locally running server.
        * Press **Play** in Unity to run the client within the Unity Editor.
    * **Browser projects**:
        * Start the web client
            ```shell
            Samples/<Sample>$ dotnet run --project WebClient/WebClient.csproj
            ```
        * Open [http://localhost:5290](http://localhost:5290).

## Samples

### Blazor Starter Project

<img align="right" src=".github/images/blazor-starter-project.png" width="320" alt="Blazor starter project screenshot" />

> * **Platform:** Browser (Blazor WebAssembly)
> * **Source:** [`metaplay-shared/blazor-starter-project`](https://github.com/metaplay-shared/blazor-starter-project)
> * **Documentation:** [Blazor Starter Project](https://docs.metaplay.io/introduction/samples/blazor-starter-project/)

The Blazor starter project is the starting point for new Metaplay games that run in the browser. The whole stack
is C#: a Blazor WebAssembly client, a Metaplay game server, and game logic that both of them run. It contains a
small clicker game to replace with your own. It is built to be developed with an AI coding agent, which can build,
run and test the game in a browser without a game engine editor, and the getting-started instructions install the
[Metaplay Agent](https://docs.metaplay.io/miscellaneous/ai-assistants/metaplay-agent.html) skills.

**Features:**

- **Example game to replace.** A clicker in which players spend clicks on auto-clickers that keep earning while the player is away.
- **Browser client.** A Blazor WebAssembly client connects to the game server over WebSocket.
- **Offline mode.** The game also runs in the browser with no game server.
- **Game configs from CSV files.** The configs are authored as CSV files, one per config entry.
- **Tests.** Unit tests cover the shared game logic, the server and the game config build, and Playwright browser tests run the web client, most of them against a real game server.
- **Bot client.** The bot plays the example game for load tests: it clicks and buys the cheapest auto-clicker it can afford.
- **Instructions for coding agents.** [`AGENTS.md`](https://github.com/metaplay-shared/blazor-starter-project/blob/main/AGENTS.md) covers building, running and testing the project, and [`AGENTS_GETTING_STARTED.md`](https://github.com/metaplay-shared/blazor-starter-project/blob/main/AGENTS_GETTING_STARTED.md) walks an agent through the first setup.
- **First deployment.** [`AGENTS_FIRST_DEPLOY.md`](https://github.com/metaplay-shared/blazor-starter-project/blob/main/AGENTS_FIRST_DEPLOY.md) walks a coding agent through deploying the game server and the web client to the cloud.

<br clear="right" />

### Hello World

<img align="right" src=".github/images/helloworld.png" width="220" alt="Hello World screenshot" />

> * **Platform:** Unity
> * **Source:** [`Samples/HelloWorld`](Samples/HelloWorld)
> * **Documentation:** [Hello World Sample](https://docs.metaplay.io/introduction/samples/helloworld/)

Hello World is a minimal Metaplay project for Unity. Its game is a click counter, so the project holds little
besides the Metaplay integration itself. When `metaplay init project` initializes Metaplay in an existing Unity
project, it adds the SDK and this sample's code to it, as a starting point for your own player state and actions.

**Features:**

- **Player actions.** Pressing the button runs a player action that increments the click counter on the client, and the server runs the same action to validate it.
- **Connection and session lifecycle.** `ApplicationStateManager` initializes the SDK, connects and starts the session. After a lost session it reconnects, either at once or after the player presses Reconnect in an error popup.
- **Offline mode.** The scene also runs with no game server, through the project's offline environment.
- **Client without a game engine.** [`RawClient/`](Samples/HelloWorld/RawClient/) is a .NET console client that runs the same shared game logic against a local server.
- **Bot client skeleton.** The bot connects and starts a session, ready to be extended with game actions.

<br clear="right" />

### Sticky Paws

<img align="right" src=".github/images/sticky-paws.jpg" width="320" alt="Attacking an enemy unit" />

> * **Platform:** Browser (Blazor WebAssembly)
> * **Source:** [`Samples/CollectibleCardGame`](Samples/CollectibleCardGame)
> * [**▶️ Play now**](https://silver-cobras-hunt-quickly-assets.p2-eu.metaplay.dev/)

Sticky Paws is a two-player collectible card game. Players build decks from their collection and take one into a
ranked match against another player, or into a practice match against a bot. The cards are deliberately simple,
because the sample is about how a live match and the players' persistent accounts affect each other: the
collection decides the deck, and a ranked result can move a card rank from the loser's collection to the winner's.

**Features:**

- **Server-authoritative turn-based match.** Each match is an ephemeral multiplayer entity. A client sends its moves as requests, and the server validates each one and issues the action that changes the match.
- **Hidden information.** Both hands and deck orders are in a server-only part of the match model that is never sent to a client, and each player receives only their own cards.
- **Exactly-once updates across entities.** After a ranked match, the winner can take a rank from a card the loser played. The match delivers the result to both player entities, retrying on failure, and each account applies a given match only once.
- **Bot takeover.** A bot covers the seat of a player who stays disconnected or keeps missing turn deadlines, so leaving a match cannot avoid a loss.
- **Custom matchmaker for live matches.** A singleton service entity pairs ranked players by rating and deck strength, and seats a bot when no opponent arrives in time.
- **Card effects as data.** Cards and keywords are CSV game configs, and card effects are composed in CSV from ten effect primitives. The config build validates them.
- **Leaderboard in a persisted entity.** A persisted singleton entity keeps the ranked leaderboard, and fills it on first start from the existing player accounts.
- **Self-play tests.** Bots play each other to check that the rules are deterministic, that a client's copy of the match agrees with the server's, and that nothing a player receives reveals the other hand.
- **Offline mode.** The collection, the deckbuilder and the card locks run in the browser with no server.
- **LiveOps Dashboard extensions.** Player cards show the newcomer shield, the collection and the decks, and a dashboard action waives a player's newcomer shield.

<br clear="right" />

### Table Stakes

<img align="right" src=".github/images/table-stakes.jpg" width="220" alt="My turn to play a card" />

> * **Platform:** Browser (Blazor WebAssembly)
> * **Source:** [`Samples/TableStakes`](Samples/TableStakes)
> * [**▶️ Play now**](https://public-cycles-beam-quickly-assets.p2-eu.metaplay.dev/)

Table Stakes demonstrates the live-service and monetization features of a free-to-play game around a simple core
game. Some of the features are built on Metaplay's own systems and others are game code on the player model, and
the sample's documentation says which approach each one uses. The core game is a real-time trick-taking card game
for four players, in which bots fill any seat that no person takes.

**Features:**

- **LiveOps Events.** The weekly themed event is a LiveOps Event. A singleton server entity keeps the coming weeks scheduled on the LiveOps timeline, from templates in the game configs.
- **Leagues.** The tournament runs on Leagues in seven-day seasons, in groups of twenty players, with milestone and placement rewards.
- **MetaOffers and in-app purchases.** Every shop item is a MetaOffer in an offer group. Some cost in-game currency and the others are in-app purchases, which use the SDK's development purchase platform.
- **Player segments.** Segments on properties such as account age, games played and validated purchases decide which offers the shop features.
- **Meta-game features built on player state and actions.** Currencies, daily rewards, missions, a spin wheel, a first-week event and cosmetics are the game's own code: state in the player model, changed by player actions.
- **Analytics events.** Every game event is a player event, emitted by game logic or the player actor, with its code in one registry.
- **Game configs from CSV sheets.** The config build validates the sheets, and new configs are published over the air from the LiveOps Dashboard.
- **LiveOps Dashboard extensions.** Player cards show cosmetics, match history, and the state of the daily reward, spin wheel, first-week event and weekly event.
- **Real-time match with hidden hands.** Four players play on a multiplayer entity that keeps the hands on the server and sends each player only their own.
- **Custom matchmaker.** The game's own singleton service entity forms a table when four players are queued or after a 5-second wait, and fills the empty seats with bots.
- **Bot takeover.** A bot covers the seat of a player who stays disconnected or misses two move deadlines in a row.
- **Offline mode.** The SDK's offline server hosts the session and a real match in the browser, with no game server.
- **Tests.** Six layers of tests run from unit tests of the shared game logic to Playwright browser tests against a real game server.

<br clear="right" />

### Lesser Legends

<img align="right" src=".github/images/lesser-legends.jpg" width="320" alt="Two heroes and a band of bandits on the hex island, with a ping saying Attack!" />

> * **Platform:** Browser (Blazor WebAssembly)
> * **Source:** [`Samples/LesserLegends`](Samples/LesserLegends)
> * [**▶️ Play now**](https://every-snakes-brush-quickly-assets.p2-eu.metaplay.dev/)

Lesser Legends is a two-player co-op tactics game. Two heroes fight growing waves of bandits on a hex island for
up to six rounds, and both players play their cards at the same time before the enemies act. Every battle runs on
the server. The sample's code covers the rules, the screens and the content, and Metaplay provides the
networking, saving, state sync between the players and config delivery.

**Features:**

- **Co-op battles on a multiplayer entity.** Each battle is an in-memory multiplayer entity whose rules are shared game logic. The clients send what their players want to do, and the server decides.
- **Custom matchmaker.** A singleton service entity pairs the two players who have waited longest, and a CPU sidekick takes the second seat after 20 seconds.
- **CPU sidekick and rejoining.** The sidekick also plays the seat of a player who stays disconnected for 30 seconds, and a new session rejoins a battle in progress.
- **Live world map.** The home screen is a map of every online player and every running battle, served by an in-memory singleton entity that every session subscribes to. A player can join the player who has waited longest for a partner from it.
- **Signals outside the game state.** Pings and each player's pointer go through the battle entity, which validates and rate-limits them and relays them without changing the battle's state.
- **Hero levels and card upgrades.** A battle's score levels up the hero and felled bandits drop gold, which together pay for card upgrades. The progress is state in the player model, changed by player actions.
- **Game configs from CSV sheets.** Heroes, cards, Deeds, enemies, islands and levels are CSV sheets. The config build validates them, and new configs are published over the air from the LiveOps Dashboard.
- **3D board in three.js.** The screens are Blazor components, and the 3D board and the world map are a three.js module. The two sides talk through a typed protocol that a test checks from both ends.
- **Installable web app and store app.** The web client can be installed from the browser, and a Capacitor project, with Android and iOS projects, packages it as a store app that updates its client from the CDN on each start.
- **Bot client.** Bots play through the same matchmaking and battles as people, at a person's pace to populate a test server, or at full speed for load tests.
- **Offline mode.** The SDK's offline server hosts the session and the player model in the browser, with no game server.
- **Tests.** Unit tests cover the battle rules, the logic of the server entities and the config build, and Playwright browser tests play the game against a real game server, including co-op battles between two browsers.

<br clear="right" />

### Ninja Time Trial

<img align="right" src=".github/images/ninja-run.jpg" width="220" alt="The ninja running a course, with an opponent&#x27;s ghost ahead" />

> * **Platform:** Browser (Blazor WebAssembly)
> * **Source:** [`Samples/NinjaRun`](Samples/NinjaRun)
> * [**▶️ Play now**](https://whole-impalas-strive-quickly-assets.p2-eu.metaplay.dev/)

Ninja Time Trial is a one-button autorunner: hold to charge a jump, let go to launch, and race the ghosts of other
players' runs up a short course. It shows how a conventional real-time game connects to a Metaplay backend: the
run plays on the client without the server, and the server decides afterwards what the run was worth.

**Features:**

- **Client-side real-time simulation.** The run is a deterministic fixed-point simulation at 60 steps per second in shared game logic. The client runs it on its own, and contacts the server only at the finish.
- **Server-side replay validation.** At the finish, the client sends only its recorded inputs. The player actor replays them through the same simulation and commits the time it computed with a server action.
- **Single-use run tickets.** Each run starts with a ticket that expires and is used up when the run is submitted, so a recording cannot be submitted twice.
- **Ghosts from a persisted entity per course.** Each course has a ghost pool entity that stores the accepted runs of named players and picks the three ghosts of each run.
- **Map rotation in a persisted singleton entity.** A map registry entity rotates the maps in play on a timer.
- **Live-tunable game configs.** Tunable values are CSV sheets and the course parts are a JSON file. Publishing a new config from the LiveOps Dashboard retunes the running game.
- **Offline practice mode.** A practice run on one map plays in the browser with no server.
- **Tests.** Unit tests cover the simulation, the player actions, the server entities and the config build, and a Playwright test plays a run through the real client.

<br clear="right" />

### Megaton

<img align="right" src=".github/images/megaton.jpg" width="220" alt="Missiles from four nations in flight across the globe, with two detonations" />

> * **Platform:** Browser (Blazor WebAssembly) and Unity
> * **Source:** [`Samples/Megaton`](Samples/Megaton)

Megaton is a real-time free-for-all for four nations on a 3D globe, in which every player launches missiles at the
others' cities and CPU nations take the seats that no player fills. It is a multi-engine sample: its browser
client, written in Blazor, and its Unity client play in the same matches.

**Features:**

- **One game on two engines.** The Blazor WebAssembly client and the Unity client share the game logic ([`SharedCode/`](Samples/Megaton/SharedCode/)) and the engine-neutral client code ([`ClientCore/`](Samples/Megaton/ClientCore/)), and each draws the game with its own engine.
- **Deterministic real-time match.** Each match is an ephemeral multiplayer entity whose rules run in step, at 10 ticks per second, on the server and every client.
- **Server-validated client actions.** A missile launch is a client action on the match, which the server validates and then runs for every participant.
- **CPU players inside the match rules.** The CPU nations are part of the deterministic rules, so they run identically on the server and the clients.
- **Custom matchmaker.** A singleton service entity forms a match when four players are queued, after a 10-second wait, or at once when a player chooses to start, and fills empty seats with CPU nations.
- **Session messages and rejoining.** Clients queue for and leave a match with messages to the player actor, and a new session rejoins a match in progress.
- **End-to-end tests shared by the clients.** Test scenarios are written once against one client interface and run on each client, and one test plays a match with both clients in it.
- **3D globe in each engine.** The web client draws the globe with three.js and the Unity client with the Universal Render Pipeline, both from the same baked world geometry.

<br clear="right" />

### Crops and Clearings

<img align="right" src=".github/images/crops-and-clearings.jpg" width="220" alt="A player standing on an allotment of land, with crops planted." />

> * **Platform:** Browser (Blazor WebAssembly)
> * **Source:** [`Samples/PersistentWorld`](Samples/PersistentWorld)
> * [**▶️ Play now**](https://pink-flowers-read-quickly-assets.p2-eu.metaplay.dev/)

Crops and Clearings is a cozy real-time farming game in persistent shared worlds.
Players walk around a world as characters that everyone there sees, buy allotments of land, grow crops, trade with
each other and dig for hidden treasure. It shows how to build lasting stateful places on Metaplay's multiplayer
entities, with players' personal inventories following them to each world they join.

**Features:**

- **Persistent worlds as multiplayer entities.** Each world is a persisted multiplayer entity with its own map. Players join and leave worlds as they please, and take actions that change the world's state.
- **Belongings in a world's custody.** A player's inventory, coins and outfit move into the world entity on joining and back home on leaving, so in-world features need no synchronization between the player and world entities.
- **Per-player hidden information in a shared world.** Every client runs the world's actions on its own copy of the world, but holds only its own player's belongings. The server's copy has every player's state, so it can decide every action.
- **Server-only secrets.** A buried treasure's tile and contents are `[ServerOnly]` state in the world's model, and the server decides what each dig turns up before the action reaches the clients.
- **State that progresses while nobody is there.** Crops ripen based on their planting time alone, whether or not anyone is present in the world.
- **All-or-nothing trading.** Two players swap items atomically, mediated by the server-side world entity that knows both players' inventories.
- **In-world chat.** Each message passes through a server-side filter hook before the world posts it.
- **Client-side movement smoothing.** The client applies simple prediction and smoothing to the world's rendering time to achieve smooth movement.
- **Game configs from CSV sheets.** Items, crops, prices and the map layouts are sheets, and a running world automatically restarts onto a newly published config.
- **LiveOps Dashboard extensions.** Worlds pages with a live map of each world, operator actions such as creating and renaming worlds, and player cards for a player's allotments, inventory and outfit.
- **Tests.** Unit tests run world actions on the server's copy of the world and on the clients' copies and compare them, and Playwright browser tests run against a real game server, with failure cases tested with dedicated hooks.
- **Bot client.** Bots play most of the game's features over the real protocol, for smoke and load tests, with behavior controlled by runtime options.

<br clear="right" />

### HelloNFT

> * **Platform:** Unity
> * **Source:** [`Samples/HelloNFT`](Samples/HelloNFT)
> * **Documentation:** [Getting Started with NFTs](https://docs.metaplay.io/feature-cookbooks/web3/getting-started-with-nfts.html)

HelloNFT adds Metaplay's NFT support to a click counter. Players bind an Immutable X wallet to their account, see
the NFT characters that the wallet owns, and spend clicks to level them up. The wallet binding works only in WebGL
builds, and Metaplay's Web3 features require a service contract.

**Features:**

- **NFTs as C# classes.** Characters are a `MetaNft` class, and the server generates each NFT's public metadata from it: the name, description and image of its character type, and its level and strength.
- **NFT collection configuration.** The server options set the collection's ledger to Immutable X, which is where the ownership information comes from.
- **Wallet binding.** A button binds the player's Immutable X wallet to the player account through Metaplay's social authentication.
- **Owned NFTs in the player model.** The server mirrors the wallet's NFTs into the player model, and the client lists them.
- **NFT transactions.** A transaction upgrades the chosen characters: it takes the cost in clicks and raises each NFT's level, and returns the clicks if the transaction fails.

<br clear="right" />

### Wordle

<img align="right" src=".github/images/wordle.png" width="220" alt="A solved Wordle puzzle" />

> * **Platform:** Unity
> * **Source:** [`Samples/Wordle`](Samples/Wordle)
> * **Documentation:** [Wordle Tutorial](https://docs.metaplay.io/introduction/samples/wordle-tutorial/)

Wordle is a Wordle clone built on Metaplay, and the finished code of the three-part Wordle Tutorial, which builds
the game step by step. The project holds the code of all three parts, and a Tutorial menu in the Unity editor
switches the client and the server between them.

**Features:**

- **Player actions (part 1).** The game is four player actions that add and delete letters, submit a guess and start the next round, with the solutions hard-coded.
- **Game configs from a CSV file (part 2).** The solution words move into a game config library built from a CSV file, and each word is validated when the config loads.
- **Server-only game config (part 3).** The solutions move to a config that only the server has, so the client never receives the solution before the round ends.
- **Server listeners and server actions (part 3).** Submitting a guess notifies the player actor, which evaluates the guess on the server and returns the result to the player model with server actions.
- **Persistent player state.** The player model keeps the guesses and their results, so a player resumes an unfinished round in the next session.

<br clear="right" />

### Trash Dash

> * **Platform:** Unity
> * **Source:** [`metaplay-shared/trashdash-sample`](https://github.com/metaplay-shared/trashdash-sample)
> * **Documentation:** [Trash Dash Sample Project](https://docs.metaplay.io/introduction/samples/trash-dash/), [Integrate Metaplay Into an Existing Game](https://docs.metaplay.io/introduction/getting-started/trash-dash/)

Trash Dash is Unity's Trash Dash endless runner sample with Metaplay integrated into it, and the finished code of
the tutorial on integrating Metaplay into an existing game. The integration adds one system at a time and keeps
the original game's structure, without extensive refactoring. Its repository is not updated for each SDK release,
so its SDK version can be older than the latest release.

**Features:**

- **Moving a local save to the server.** A one-time action migrates the existing save file into the player model. State that the client still owns, such as the selected character and the missions, is uploaded as snapshots.
- **Player actions around a client-run game.** A run starts and ends with player actions, and the server keeps the currencies, rank, high scores and run history. It accepts the run results as the client reports them.
- **Game configs from Google Sheets.** The configs define the track tuning values and the shop items, and update the game without a client release.
- **Purchases priced by game configs.** Consumables, characters and accessories are bought with an action that reads the price from the game configs. Themes and revives still take the price from the client.
- **Player segments.** Segments use player properties such as rank, currency balances and the time since the last login, for example players who reached rank 3 or have not logged in for 30 days.
- **Experiments.** A/B test variants override track tuning values in the game configs.
- **LiveOps Events.** A theme event makes a theme available while it is active, and unlocks it for good after a set number of runs with it.
- **Analytics events.** Events record run starts and ends, rank-ups and the items bought in the shop.
- **LiveOps Dashboard extensions.** Player cards show runs, consumables and high scores, and a dashboard action grants currency.

<br clear="right" />

### Idler

<img align="right" src=".github/images/idler.png" width="220" alt="Idler screenshot" />

> * **Platform:** Unity
> * **Source:** [`Samples/Idler`](Samples/Idler)
> * **Documentation:** [Idler Sample](https://docs.metaplay.io/introduction/samples/idler/)

Idler is an idle game in which players invest gold to unlock and upgrade producers that generate gold over time.
Metaplay uses it as a test bed for SDK features, so its game is deliberately simple while it implements a wide
range of features.

**Features:**

- **Idle gameplay in shared game logic.** Producers earn gold on timers in game logic that runs on both the client and the server, and that also covers the time the player was away.
- **Guilds.** The SDK's guild framework is used with guild recommendations, search, invite codes, and transactions that change a player and a guild together. The bot clients exercise it.
- **Leagues.** Two leagues run side by side. One scores producer upgrades per season, with promotion and demotion across five ranks, and the other scores won PvP battles.
- **Asynchronous matchmaker.** The SDK's asynchronous matchmaker picks a PvP opponent by rating, and the server decides the battle by comparing the two ratings.
- **Parties as ephemeral multiplayer entities.** A party has a member list and a chat.
- **Activables and LiveOps Events.** Happy hours are activables on a schedule, and special producer events are implemented both as activables and as LiveOps Events.
- **MetaOffers and in-app purchases.** Offers and offer groups are MetaOffers, next to in-app products that grant fixed amounts of gold and gems, with a refund handler.
- **Player segments and experiments.** The player properties for segments include gold, gems, producer level, country and account age, and experiments change game config values.
- **Game configs from Google Sheets, and localization.** The configs are built from a Google Sheet, and the game's texts are localized into English and Finnish.
- **Analytics events.** Events record producer unlocks and upgrades, guild events and league division results.
- **Custom Admin API endpoints.** Two endpoints unlock a producer and set a player's wallet, each with its own permission and audit log event. The LiveOps Dashboard's producers card and wallet action call them.
- **Bot clients.** Bots upgrade producers, use guilds, join a league, request PvP battles and make fake in-app purchases, including invalid and duplicate ones.
- **Kubernetes secrets.** An example runtime option, off by default, shows how to read a Kubernetes secret.

<br clear="right" />

### Orca

<img align="right" src=".github/images/orca.png" width="220" alt="Merge board partially visible" />

> * **Platform:** Unity
> * **Source:** [`metaplay-shared/orca`](https://github.com/metaplay-shared/orca)
> * **Documentation:** [Orca Sample](https://docs.metaplay.io/introduction/samples/orca/), [Orca - Architecture Overview](https://docs.metaplay.io/introduction/samples/orca/orca-arch.html)
> * [**▶️ Play now**](https://orca-demo-assets.p1.metaplay.io/)

Orca is a fully-featured, story-driven merge-2 mobile game, in which players merge items, construct buildings and
complete missions for heroes across a set of islands. It is a version of Secret Shores, a free-to-play game by
[Zaibatsu Interactive](https://zaibatsu.fi/) that runs on Metaplay, modified to serve as Metaplay's live demo and
open-sourced together with Zaibatsu. It has all the systems needed to soft launch a game, from progression and
economy to monetization and LiveOps tooling. Its code is licensed under Apache 2.0, but its art and other assets
may only be used within the sample.

**Features:**

- **Merge-2 gameplay with server-side validation.** Board moves and in-game purchases are player actions that carry only ids and coordinates, and the server validates each one against the player model and the game configs.
- **Data-driven tutorial and story.** A designer-authored trigger system in the game configs starts dialogues, highlights UI and unlocks features in reaction to game events.
- **Game configs from Google Sheets.** The configs define the items, islands, heroes, tasks and market, and update over the air.
- **Activables.** Activity events with reward levels and a premium pass, discount events and daily task events run on schedules.
- **LiveOps Events.** There are two event types: a currency multiplier, and a merge event that rewards players by their merge score when it ends.
- **In-app purchases.** Purchases use Metaplay's in-app purchase flow, and a product grants currencies and items, unlocks an island area or starts a VIP pass.
- **Offers targeted with player segments.** The shop's offer groups are MetaOffers targeted with player segments, such as players who have unlocked an island and high spenders.
- **Experiments.** Three A/B tests change energy costs, energy regeneration and the experience needed to level up.
- **Analytics events.** Events record progress and economy, such as level-ups, item discoveries, claimed rewards, executed triggers and wallet balances.
- **Localization.** The game's texts are built from a spreadsheet with Metaplay's localization builds.
- **LiveOps Dashboard extensions.** Player cards show the merge board, heroes and inventory, and an action for rewarding currency has its own Admin API endpoint, permission and audit log event.

<br clear="right" />

## License

Copyright Metaplay. The samples in this repository are licensed under the [Apache License 2.0](LICENSE). The Metaplay SDK they build on, including its dashboard packages, is licensed separately, under the Metaplay SDK License. Third-party fonts and code keep their own licenses, which are next to them.
