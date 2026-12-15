# Bots

The bot client ([`Backend/BotClient/`](../Backend/BotClient/)) runs headless players against a game server, over the same
protocol as the web client. Each bot logs in as a player, joins a world, walks around, drops items and picks up what others
dropped, and now and then trades, farms an allotment, visits the merchant, chats and digs for treasure. It does each of these
with the same world actions that the web client sends. So the bots fill a world for a demo, smoke-test most of the game's
features, and load the server. They are worth a look because they play by a player's rules and with a player's information:
a bot sees only its own belongings, and hunts a treasure from its hint, never from its secret tile. Their behaviour is in
runtime options that can be changed while they run.

## The pieces

| File | What |
| --- | --- |
| [`BotClient.cs`](../Backend/BotClient/BotClient.cs) | A bot's session: getting into a world, walking, and the item traffic. Built on the SDK's `BotClientBase`. |
| [`BotWorldClient.cs`](../Backend/BotClient/BotWorldClient.cs) | The bot's client of the world it is in: the web client's `WorldClient` without the browser. |
| [`BotChoices.cs`](../Backend/BotClient/BotChoices.cs) | The choices: which world, which tile, what to drop, which stack to pick up or walk to. |
| [`BotErrandRunner.cs`](../Backend/BotClient/BotErrandRunner.cs) | Runs the errands: trading, farming, the merchant, chat and treasure. |
| [`BotErrands.cs`](../Backend/BotClient/BotErrands.cs) | The errands' choices and their timings. |
| [`DropAndPickUpCycle.cs`](../Backend/BotClient/DropAndPickUpCycle.cs) | The `DropAndPickUp` activity. |
| [`BotItemTallies.cs`](../Backend/BotClient/BotItemTallies.cs) | The counts of item traffic and errands that the bot client logs. |
| [`BotBehaviourOptions.cs`](../Backend/BotClient/BotBehaviourOptions.cs) | The `BotBehaviour` options. |
| [`Config/Options.base.yaml`](../Backend/BotClient/Config/Options.base.yaml), [`Config/Options.local.yaml`](../Backend/BotClient/Config/Options.local.yaml) | The options files. |

The choices are plain functions of the bot's copy of the world, so the unit tests compile in the choice, errand,
activity and tally files and test them without a server ([below](#tests)).

## Running bots

`metaplay dev botclient` runs the bot client against a local server (`metaplay dev server`). Everything after `--` goes to the
bot client as runtime options:

```bash
metaplay dev botclient                                                    # 3 bots (Config/Options.base.yaml)
metaplay dev botclient -- -MaxBots=50                                     # 50 bots
metaplay dev botclient -- --BotBehaviour:TargetWorldId=World:0000000123   # aim every bot at one world (its id is on the dashboard)
metaplay dev botclient -- --BotBehaviour:ItemTraffic=false                # bots that only walk
metaplay dev botclient -- --BotBehaviour:ErrandPace=0                     # bots that walk and drop and pick up items, with no errands
metaplay dev botclient -- --BotBehaviour:Errands=Trade                    # bots whose only errand is trading
metaplay dev botclient -- --BotBehaviour:WorldChoice=Random               # bots spread over the worlds at random
metaplay dev botclient -- --BotBehaviour:Activity=DropAndPickUp           # bots that stand and drop and pick up a stack of their own
```

`Bot:MaxBots` and `Bot:ExpectedSessionDuration` are the SDK's bot options, set in `Options.base.yaml`. A bot's
session ends after about that long, which takes its player out of the world, and a new bot takes its place.

**Everything at once.** `python tools/run-local.py` brings up a server on the game's own config and timings, its dashboard, the
web client and bots aimed at a new world, all on free ports, and prints the URLs. Ctrl+C stops it all.
The server's UDP transport is off there, as on the E2E harness's stack, so that the bots' traffic takes the path a browser's
does.

| Option | Does |
| --- | --- |
| `--bots N` | How many bots (0 for none). |
| `--world NAME`, `--layout ID` | The name and map layout of the world it creates. |
| `--no-world` | Creates no world: the bots choose for themselves. |
| `--treasure-every DURATION` | Sets the world's own treasure interval, such as `3m`, so that the bots have treasure to dig for ([`treasure.md`](treasure.md#operators)). |
| `--walking-only` | Bots that only walk (`BotBehaviour:ItemTraffic=false`). |
| `--bot-option K=V` | One more bot client option, repeatable. `BotBehaviour:*` options go into the bots' options file, where they can be changed while the bots run. |
| `--trimmed`, `--test-timings` | Serve the published, trimmed client; or use the test suite's short config and timings. |
| `--detach`, `--stop` | Leave it all running and return; stop what is left running. |

`--help` lists them all, with their defaults. For example:

```bash
python tools/run-local.py --bots 49 --layout Hollow
python tools/run-local.py --walking-only --bot-option BotBehaviour:WalkIntervalMax=00:00:02
python tools/run-local.py --bot-option BotBehaviour:ErrandPace=5
python tools/run-local.py --treasure-every 3m
```

**Against a cloud environment**, `metaplay dev botclient -e <environment> -- -MaxBots=20` runs the bot client on your machine
against that environment's server. The CLI adds `--Bot:ServerHost` and `--Bot:EnableTls=true`, so the same `Options.local.yaml`
applies, and a `TargetWorldId` is a world from that environment's dashboard.

## Getting into a world

A bot does what the web client does to get into a world ([`worlds.md`](worlds.md)):

1. **It waits until its belongings are home** (`PlayerModel.Custody.IsHome`, [`custody.md`](custody.md)).
2. **It asks for the world list** (`PlayerRequestWorldList`) and chooses a world (`BotChoices.ChooseWorld`). With
   `WorldChoice=Fullest`, the default, it is the world with the most players online that isn't full, so the bots pile into one
   world. With `WorldChoice=Random`, it is any world that isn't full, so the bots spread over the worlds.
3. **It joins** (`PlayerJoinWorld`). If the world is full or gone, the bot leaves it out and asks for the list again. If the
   join fails for a reason that may pass, it tries again after a few seconds.
4. **It creates a world** (`PlayerCreateWorld`) when two lists in a row have nothing to join. Creating a world is a
   development action, so a bot does it only where the server allows those, as a local server does; for real players,
   operators create the worlds.

With `TargetWorldId` set, every bot joins that world directly, tries again until it gets in, and never creates one.

**The world client.** `BotWorldClient` holds the bot's copy of the world, which the world's actions keep up to date. It is
also the world model's client listener, because some outcomes reach the bot only that way, such as its own refused actions
and every dig in the world. A copy that diverges from the server's throws, since a bot has nobody to tell, and a drift
that the debug check of the belongings in custody finds is logged as an error and ends the bot's session.

## Walking and items

A bot's `Activity` is `Wander` by default:

- **Walking.** Every so often, the bot walks to a random walkable tile nearby (`WalkIntervalMin`, `WalkIntervalMax`,
  `WalkRadius`).
- **Dropping.** Every so often, while it stands still, the bot drops a few of a random item type, keeping some of each
  (`DropIntervalMin`, `DropIntervalMax`, `DropCountMax`, `MinItemsKept`). It holds a drop back while the world's ground is near
  its limit (`GlobalConfig.MaxGroundItemsPerWorld`).
- **Picking up.** When the bot stands within reach of a stack it may pick up, it picks the stack up by chance
  (`PickUpChance`). It never picks up its own drops: a bot drops things for others.
- **Seeking.** Some of its walks (`SeekChance`, `SeekRadius`) go to the nearest stack it may pick up instead of to a
  random tile.

Each drop and pick-up is a world action on the bot's belongings, which the world has in custody while the bot is in it
([`custody.md`](custody.md), [`inventory-and-outfit.md`](inventory-and-outfit.md)). A bot keeps some of everything and picks
up what others drop, so the items keep moving between the bots rather than draining to the ground. `ItemTraffic=false` turns
dropping, picking up and the errands off, and leaves only the walking.

## Errands

Between their walks, the bots also trade, farm, visit the merchant, chat and dig for treasure (`BotErrandRunner`, with the
choices in `BotErrands`). Each errand sends what the web client sends for it.

**How an errand runs.** Each errand comes due at its own rate, first at a random time within one interval of the bot
entering a world (farming soon after), so that bots that arrive together don't run their errands together. The rates are in
the `ErrandPace` option's description in [`BotBehaviourOptions.cs`](../Backend/BotClient/BotBehaviourOptions.cs), which
`tools/run-local.py --help` repeats. One errand runs at a time. An errand walks the character to
where it needs to be, then sends its actions one at a time, each after the world has answered the last one. While an errand
or a trade is under way, the bot doesn't walk on its own or drop, so that its inventory stays as the errand saw it.

**What a bot keeps.** What a bot gives away (its sales, its goods in trades and its drops) is only what it has spare
(`BotErrands.Spare`), so that it can always go on farming and digging. It keeps a few seeds of each kind, a shovel, and the
coins for an allotment, or for seeds once it has one.

### Trading

- Now and then, a bot with something spare walks up to a nearby bot that is free to trade and proposes a trade.
- A bot proposes trades only to bots. The SDK gives bot accounts the lowest 2^32 player ids, which is how a bot tells them apart
  (`BotErrands.IsBot`).
- A bot accepts every trade proposed to it, by a bot or a player.
- In a trade, a bot sets its goods once: up to `BotErrands.MaxGoodsCount` of one thing it has spare. It confirms each
  revision of the trade after the same pause on Confirm as the web client's, and cancels a trade that has stalled.

How trades work is in [`trading.md`](trading.md).

### Farming

Now and then, a bot goes to its allotment, to the tile from which it reaches the most work, harvests the ripe crops in
reach and plants seeds. In a world where it has no allotment, it first buys the vacant one nearest to it, if more than half
of the world's allotments are vacant, so that players can still find one. See [`allotments.md`](allotments.md) and
[`crops.md`](crops.md).

### The merchant

Now and then, and as soon as the merchant's handout is there for it, a bot with business at the merchant walks to a
tile beside it. There it claims the handout, sells what it has spare beyond `BotErrands.KeptForTrades` of each kind, which it
keeps for trades, and buys a shovel, or seeds for its allotment, when it runs short. See [`merchant.md`](merchant.md).

### Chat

Now and then, a bot says a line from a fixed list, within the chat's rate limit, which it keeps as the web client does
([`chat.md`](chat.md#the-rate-limit)).

### Treasure

A bot hunts a treasure as a player would, with nothing a player doesn't have: the hint, the map, and every dig in the world.

- **Deciding.** As a bot first sees a treasure, it decides by chance whether to hunt it
  (`TreasureHuntChance`).
- **Setting out.** A bot that hunts it starts a little after the burial, each bot at a random time of its own, and only with a
  shovel. Some of them say so in the chat (`BotErrands.TreasureChatChance`).
- **Where to dig.** From the hint, the bot works out which plain grass tiles of the hint's region the hint points to, by the
  rule that [`tools/mark-treasure-tiles.py`](../tools/mark-treasure-tiles.py) marks the layouts with
  (`BotErrands.SearchTilesOf`). It digs those near it, and while the treasure is still buried, searches again now and then.
- **Ruling tiles out.** Every dig in the world that turns up nothing rules its tile out for every bot. With every tile the
  hint points to ruled out, the bot digs the rest of the region's plain grass.

How treasure works is in [`treasure.md`](treasure.md).

### Choosing the errands

`ErrandPace` runs the errands that many times as often: 2 runs them twice as often, and halves a hunting bot's wait after a
burial too. 0 turns them off, along with the bots' answers to trades and their keeping of what farming and digging need out of
their drops. Walking only (`ItemTraffic=false`) and `Activity=DropAndPickUp` run no errands either.

`Errands` picks which errands the bots run, all of them by default: `--BotBehaviour:Errands=Trade` for trading only, and several
as `--BotBehaviour:Errands:0=Farm --BotBehaviour:Errands:1=Chat` on the command line or `Errands: [Farm, Chat]` in an options
file. A bot accepts the trades proposed to it whichever errands it runs.

## Drop and pick up

With `Activity=DropAndPickUp`, the bots are a steady stream of drops and pick-ups instead, without the walking and searching
([`DropAndPickUpCycle.cs`](../Backend/BotClient/DropAndPickUpCycle.cs)). Each bot walks once, to a random tile within
`WalkRadius`, so that they don't all stand on the spawn point. Then it stands there and, over and over, drops
`DropAndPickUpCount` items of something it holds beyond `MinItemsKept`, waits until the stack is on the ground, picks it
up, waits until it is back in its inventory, and waits `DropAndPickUpInterval`.

## The options

The `BotBehaviour` options ([`BotBehaviourOptions.cs`](../Backend/BotClient/BotBehaviourOptions.cs)):

| Option | What it does |
| --- | --- |
| `Activity` | `Wander` (the default), walking with the item traffic and errands; or `DropAndPickUp`. |
| `WalkIntervalMin`, `WalkIntervalMax` | The wait between one bot's walks. |
| `WalkRadius` | How far, in tiles each way, a bot picks its next destination. |
| `TargetWorldId` | A world for every bot to join, such as `World:0000000123`. Unset by default. |
| `WorldChoice` | How a bot picks from the world list: `Fullest` (the default) or `Random`. |
| `ItemTraffic` | Whether the bots drop and pick up items, and run errands. On by default. |
| `DropIntervalMin`, `DropIntervalMax` | The wait between one bot's drops. |
| `DropCountMax` | The most items of one type a bot drops at once. |
| `MinItemsKept` | How many of each item type a bot keeps. |
| `PickUpChance` | The chance a bot picks up a stack it comes within reach of. |
| `SeekChance` | The chance a walk goes to the nearest stack instead of a random tile. |
| `SeekRadius` | How far, in tiles each way, a bot looks for a stack to walk to. |
| `ErrandPace` | How often the errands run, as a multiple of their rates. |
| `Errands` | Which errands run: `Trade`, `Farm`, `Merchant`, `Chat`, `Treasure`. All of them by default. |
| `TreasureHuntChance` | The chance a bot hunts a treasure at all. |
| `DropAndPickUpCount` | In `DropAndPickUp`, how many items a bot drops each time. |
| `DropAndPickUpInterval` | In `DropAndPickUp`, the wait after each pick-up. |
| `ItemTallyInterval` | How often the bot client logs its bots' counts. |

Durations are written as .NET writes a `TimeSpan`, such as `00:00:02` for two seconds. The bot client checks the values as it
loads them, and refuses one out of range, such as a negative interval or a chance above 1.

## Changing the options while the bots run

The bot client reloads its options files when they change, and the bots take a change at their next step:

| Option | Takes effect |
| --- | --- |
| `Activity` | At once, dropping what the bot was doing. A bot switching to `DropAndPickUp` makes its one walk first. |
| An interval | At the next wait. |
| `TargetWorldId`, `WorldChoice` | At the bot's next choice of a world. A bot stays in the world it is in. |
| `TreasureHuntChance` | For the treasures a bot hasn't decided on. |
| `Errands` | As each errand comes due. One under way goes on to its end. |

The bot client logs `Bot behaviour changed: ...` with every value, once for all its bots. It hears of a change from the
operating system's file notifications, which can now and then go missing on a busy machine: if a saved change isn't logged
within a few seconds, save the file again. A value on the command line or in the environment wins over the files and never
changes, so leave off them what you mean to change.

Where to edit:

- **With `tools/run-local.py`**, `tmp/run-local/bot-options.yaml`. The script writes it afresh as it starts the bots, with their
  `BotBehaviour` values (the world it aims them at, `--walking-only`, and each `--bot-option BotBehaviour:...`) and every other
  option commented out at its default. In the foreground, it echoes each change, or its refusal.
- **With `metaplay dev botclient`** (or `dotnet run` in `Backend/BotClient`), `Backend/BotClient/Config/Options.local.yaml`,
  which the bot client reads after `Options.base.yaml`; it holds an example. Or a file of your own, named in the
  `METAPLAY_OPTIONS` environment variable. That variable replaces the list of files, so name those two first. Its paths are
  relative to `Backend/BotClient`, or absolute without a drive letter, since a path with a `:` is refused:
  `METAPLAY_OPTIONS="Config/Options.base.yaml;Config/Options.local.yaml;/work/bots.yaml"`.
- **Against a cloud environment**, the same `Options.local.yaml` applies, since the bot client runs on your machine.

**A change the bot client can't take** is logged as an error and changes nothing: a value that doesn't parse or a key it
doesn't know (`Could not parse application configuration`), or a value out of range (`Failed to update RuntimeOptions`,
after five tries a second apart). A file that isn't YAML at all is passed over without a word. Either way the bots keep
what they had, and the next save that is right takes.

## Logs

Every `ItemTallyInterval`, the bot client logs the counts of all its bots so far
([`BotItemTallies.cs`](../Backend/BotClient/BotItemTallies.cs)):

- `Item traffic of all bots so far: ...`: the drops and pick-ups sent, landed and refused, by reason, and their rate since
  the last report.
- `Errands of all bots so far: ...`: what each errand did, and the errand actions refused, by reason.

The bot tests read the counts back from these lines, so their wording stays stable. As its session ends, each bot logs its
own: `Session ending: N moves sent, M refused`, then its item traffic and errands.

## Smoke and load testing

The bots use the real protocol and the real actions, so a run of them exercises most of the game, custody's check-ins and
check-outs included. Bots on a local server run with the server's consistency checks on, so an action that changes
checksummed state where it shouldn't is logged as an `Illegal state modification`. What to look for after a run:

- errors in the server's log and the bot client's;
- refusals in the counts above, by reason, which show a rule the bots and the world disagree on;
- a divergence or a custody drift in a bot's log, which is a bug.

For load, `-MaxBots=50` fills one world (`GlobalConfig.MaxPlayersPerWorld`). With more, the rest join the next fullest world,
or create one where the server allows it; with `WorldChoice=Random`, they spread over all the worlds. `Activity=DropAndPickUp` with a short `DropAndPickUpInterval` gives a
steady stream of world actions that change belongings in custody, each saved with the world.

## Tests

**Browser tests.** [`BotsTests`](../WebClient.Tests/BotsTests.cs) launches the built bot client as a process against the E2E
stack ([`BotClientProcess.cs`](../WebClient.Tests/BotClientProcess.cs); the harness builds it with the stack; by hand, build
`Backend/BotClient` first). It aims the bots at a world of its own with `BotBehaviour:TargetWorldId`, so that they don't
wander into another test's, and watches them arrive and walk, drop stacks that other bots pick up, drop and pick up a stack
of their own over and over, and run their errands at a high `ErrandPace`: buy an allotment, plant it and harvest it, sell to
the merchant and chat. Trading has a test of its own, because a bot proposes a trade only to a bot standing still near it,
which wandering bots are only by luck: there the bots run only the trade errand and all stay at the spawn point. Another test
has every bot hunt every treasure (`TreasureHuntChance=1`, so that the test doesn't depend on the draw), and watches them buy
shovels at the merchant and find a treasure that an operator buries near them through the admin API, from its hint alone.

The tests see the bots through the world's details in the admin API (its map, treasure and chat) and the bot client's own
logged reports of its item traffic and its errands (`BotClientProcess.LastItemTallies` and `LastErrandTallies`). The bot
client's logs are in the harness's log directory, next to the server's, where the server's consistency checks, which run
for the bots' players, log an illegal state modification an errand makes. The bot client reads `Config/Options.base.yaml`
and not the local file, which a developer may be editing for bots of their own; one test gives it an options file of its
own (`StartWithOptionsFile`) and rewrites it to see the bots take up the change.

The tests start their bot clients at the same time, so before the first one of a test run starts,
`BotClientProcess.PrepareSerializer` runs the bot client alone to compile its generated serializer if it is out of date.
Otherwise each bot client could compile it into the same file at once, and one could stop.

**Unit tests.** [`BotChoicesTests`](../Backend/SharedCode.Tests/BotChoicesTests.cs) tests the bot's choices and the
drop-and-pick-up cycle, and [`BotErrandsTests`](../Backend/SharedCode.Tests/BotErrandsTests.cs) the errands' choices, from
the bot client's files compiled into the shared-code unit test project. `BotErrandsTests` also runs bots' trades and treasure
searches through their errand runners on a test world, checks that a bot runs only the errands it is given and takes up a
change of them, and checks that on every shipped layout the tiles a bot reckons a hint points to are exactly the layout's
server-only treasure tiles of that label.

## See also

- [`worlds.md`](worlds.md): the world list, joining and leaving.
- [`custody.md`](custody.md): the belongings the bots' actions change.
- [`trading.md`](trading.md), [`treasure.md`](treasure.md), [`chat.md`](chat.md), [`merchant.md`](merchant.md),
  [`allotments.md`](allotments.md), [`crops.md`](crops.md): the features the errands use.
- [`hidden-information.md`](hidden-information.md): what a bot's copy of the world can see.
