# Buried treasure

From time to time a world buries a treasure on a secret tile. Everyone in the world gets a hint, such as "by the water in the
north-west part of the clearing", and players dig with a shovel to find it. The first to dig in the right place gets the
treasure's contents. The interesting part is the secret: the treasure's tile and contents live in the world's model, and
digging is a world action. The SDK's `[ServerOnly]` attribute keeps the secret out of everything sent to clients: model
state, game config and an action's members. The server decides what each dig turns up before the action is sent to clients,
so a client learns only what the server chooses to expose.

## The pieces

| Where | What |
| --- | --- |
| [`WorldTreasure.cs`](../SharedCode/Treasure/WorldTreasure.cs) | The public state (`WorldTreasure`, `BuriedTreasure`), the secret state (`TreasureSecrets`), and the rules (`TreasureRules`). |
| [`TreasureActions.cs`](../SharedCode/Treasure/TreasureActions.cs) | `WorldDig`, which a player sends, and `WorldBuryTreasure` and `WorldRemoveTreasure`, which the world's actor issues. |
| [`TreasureConfig.cs`](../SharedCode/Treasure/TreasureConfig.cs) | The hints, the contents, the layouts' candidate tiles, and the config build's checks of the hints, the contents and the timings. |
| [`WorldActor.Treasure.cs`](../Backend/Server/Treasure/WorldActor.Treasure.cs) | The schedule, the burial, and the operators' requests. |
| [`WorldController.Treasure.cs`](../Backend/Server/AdminApi/Controllers/WorldController.Treasure.cs) | The admin API's endpoints and audit log events. |
| [`WebClient/Components/Treasure/`](../WebClient/Components/Treasure/) | The hint, the Dig button and their texts. |

## Public and secret

Everything about a treasure is in the world's model or its config, split by who may see it:

| What | Where | Who has it |
| --- | --- | --- |
| Whether a treasure is waiting, its id, its hint's label, its region and when it was buried | `WorldModel.Treasure` | Every client |
| Its tile, its contents, when the next one is buried, and the world's own interval | `WorldModel.TreasureSecrets`, `[ServerOnly]` | The server; saved with the world |
| The tiles a treasure can be buried on, and their labels | `MapLayoutInfo.TreasureSpots`, `[ServerOnly]` config | The server |
| What a treasure holds | `TreasureContents`, whose `Entries` are `[ServerOnly]` config | The server |
| The burial interval and its spread | `GlobalConfig.TreasureBurialInterval` and `TreasureBurialSpread`, `[ServerOnly]` | The server |
| The hint texts, the dig cooldown and the shovel item | Config | Everyone |

`[ServerOnly]` keeps a member of the model or of the config out of what clients get
([`hidden-information.md`](hidden-information.md#how-the-model-splits-it)).

**Only server-side code reads the secrets.** A client's copy of `TreasureSecrets` is empty, and its copy of the server-only
config has defaults, so anything that runs on every copy (an action's execution, or a tick) must never read them, or the copies
would diverge. The rules that read them (`TryChooseBurial`, `IsBurialDue`, `NextBurialDelay`, `GenerateContents`) are called
only by the world's actor, the dig's result is decided in `WorldDig.AugmentOnServer`, and the actions write the secrets only
on the server's copy (`WorldModel.IsServerCopy`).

## Where a treasure can be

A map layout marks the tiles a treasure can be buried on as `D:<label>`: grass, drawn like any other, whose label names what
it is near. Each label is a row of `TreasureHints.csv`, whose text players read in the hint, such as "by the water".

A script, [`tools/mark-treasure-tiles.py`](../tools/mark-treasure-tiles.py), makes the marks: plain grass next to water
is marked `pond`, and other plain grass next to a prop is marked with the label that the prop's `Hint` names. Its
`--check` fails a layout that isn't marked as the rule says. The config build refuses a mark with an unknown label, or
one that can't be walked to from the spawn point; the details are in
[`GameConfigSource/README.md`](../GameConfigSource/README.md#buried-treasure).

The region is one of nine: the map divided into a 3 × 3 grid, from `NorthWest` to `SouthEast` with `Center` in the middle
(`MapLayoutInfo.TreasureRegionOf`, [`MapLayout.cs`](../SharedCode/World/MapLayout.cs)). Together, the label and the region are
the hint.

The marks are server-only, so to a client a marked tile is plain grass. The rule isn't secret, though: a player who reads
"by the water in the north-west" can look at the map and work out which tiles it means. That is the game, and the bots play it
the same way ([`bots.md`](bots.md#treasure)).

## Burying

The world's actor keeps the schedule (`WorldActor.UpdateTreasure`). It runs as the world starts, every few seconds on a timer
(`CheckTreasure`), and after a treasure is found or removed:

- While a treasure is waiting, or the layout has no marked tiles, nothing happens. A world has at most one treasure at a time.
- With no burial scheduled, it schedules one: the configured interval plus a random part of the spread, or exactly the world's
  own interval if an operator has set one (`TreasureRules.NextBurialDelay`).
- Once the time has come, it buries one.

The schedule is cleared when a treasure is found or removed, so the clock for the next one starts then, and a new world buries
its first treasure one interval after it starts. The schedule is saved with the world, but a world buries nothing while it
isn't running: one that wakes past its burial time buries one treasure at once, however long it slept.

**A burial** (`TryBuryTreasure`) picks one of the layout's marked tiles and the contents at random
(`TreasureRules.TryChooseBurial`), from a random generator of the actor's own, which no client can predict. It then issues
`WorldBuryTreasure`, a server action whose `HintLabel` and `Region` are public, and whose `Tile` and `Contents` are
`[ServerOnly]` members: the SDK leaves them out of the action it sends to clients. Every copy records the public part in
`WorldModel.Treasure`, and only the server's copy records the secret part. The server log names the tile and contents only at
Debug level.

## Digging

`WorldDig` is a world client action with no parameters: a player digs the tile their character is on.
`TreasureRules.CheckDigger` checks, in order:

1. The player's character is in the world.
2. The player has a shovel (`GlobalConfig.ShovelItem`), and their last dig was at least `TreasureDigCooldown` ago.
   These two need the digger's belongings in custody, so they run only on the server and the digger's own client.
3. The tile can be dug: it is walkable and on no allotment (`MapLayoutInfo.IsDiggable`).

The tile comes last because it depends on where the character is, which the world judges at its own time while the client
draws the character a little behind or ahead of it. With the tile checked last, the Dig button shows the reasons that don't
change with walking, such as a missing shovel, first.

**The server decides the result.** `WorldDig.AugmentOnServer` runs the same checks on the server just before the action, and
only for a dig that passes them, it compares the tile with the secret one: `Result` is `Found`, with the treasure's
`Contents`, if they match, and `Nothing` otherwise. Every copy then runs the action with those members:

- The digger's last dig time is set, where the belongings are visible.
- On a find, the treasure leaves `WorldModel.Treasure`, the chat says who found it, and the contents go into the finder's
  inventory in custody, where it is visible. The server's copy clears the secrets and tells the world's actor
  (`IWorldModelServerListener.OnTreasureFound`), which schedules the next treasure.
- The client listener hears `OnDug` on every client, and a refused dig as `OnDigRefused`, only on the digger's client.

The contents reach the finder's inventory in the same action that takes the treasure out of the ground, so a crash can't lose
them or give them twice: the world's next save has both or neither.

## What each client learns

| A client learns | When |
| --- | --- |
| That a treasure is waiting, its hint and its region | As it is buried, or as the player arrives |
| Who dug, on which tile, and whether they found the treasure | For every dig that passed the checks |
| What the treasure held | When it is found: `Contents` travels in the action to every client, though the web client shows it only to the finder |
| Why a dig was refused | Only the digger, for their own dig |

A client never learns the tile before the treasure is found, the tiles a treasure could be on, or what the next one will hold.
A refused dig says nothing about the treasure, because the result is decided only for a dig that passes the checks. An
accepted dig that finds nothing tells every client that the tile is empty, so others can rule it out too. They could see
the digger standing there anyway.

## Operators

The world's page in the LiveOps Dashboard has a Treasure card
([`WorldTreasureCard.vue`](../Backend/Dashboard/src/views/WorldTreasureCard.vue)), which shows the treasure's whole status,
secrets included, from the world's details (`GET /api/worlds/{id}`): the waiting treasure, or else when the next one is due,
and the interval in use, the config's or this world's own. The map card
([`WorldMapCard.vue`](../Backend/Dashboard/src/views/WorldMapCard.vue)) marks the treasure's tile, and can show every tile a
treasure can be buried on.

The card's buttons bury a treasure now, unless one is waiting, remove the waiting one, and set or clear this world's own burial
interval. A new interval reschedules the next burial from now, while no treasure is waiting. The buttons' admin API endpoints,
the permission they take and their audit log entries are in [`dashboard.md`](dashboard.md#the-admin-api).

The world's own interval is for demos and tests: `tools/run-local.py --treasure-every 3m` sets it on the world it
creates, so that its bots have treasure to dig for.

## The web client

- **The hint** ([`TreasureHint.razor`](../WebClient/Components/Treasure/TreasureHint.razor)) shows under the top bar while a
  treasure is waiting: "They say there's a treasure buried by the water in the north-west part of the clearing…"
  ([`TreasureText.cs`](../WebClient/Components/Treasure/TreasureText.cs)).
- **The Dig button** ([`DigButton.razor`](../WebClient/Components/Treasure/DigButton.razor),
  [`DigButtonState.cs`](../WebClient/Components/Treasure/DigButtonState.cs)) is always there. It is disabled without a shovel,
  counts down the cooldown, and is disabled on an allotment, judged at the world's drawing time by `DigButtonStates.For`,
  which makes `CheckDigger`'s checks in the same order.
- **The outcome** is a note: "Found in the treasure: ..." with what it held, or "Nothing here.". A refusal gets a note of its own,
  such as "Catch your breath first" during the cooldown.

## Config

| Member | Meaning |
| --- | --- |
| `TreasureBurialInterval` (server-only) | The shortest time from one treasure being found or removed until the next is buried. |
| `TreasureBurialSpread` (server-only) | The most time added to the interval at random. 0 makes the interval exact. |
| `TreasureDigCooldown` | How long a player waits between digs. |
| `ShovelItem` | The item type a player digs with. |

These are in [`Global.csv`](../GameConfigSource/Global.csv). A treasure holds what `TreasureContents.csv` lists, coins
and seeds in the shipped sheet. The merchant sells the shovel, and the starter kit doesn't include one
([`merchant.md`](merchant.md)). The checks are `TreasureConfigValidation` in
[`TreasureConfig.cs`](../SharedCode/Treasure/TreasureConfig.cs), except the check that a marked tile can be walked to
from the spawn point, which is the layout's (`MapLayoutParser`).

## Adapting it

- **Another secret in a world** follows the same pattern: the public part in the shared model, the secret part in a
  `[ServerOnly]` member written only on the server's copy, server-only config for what decides it, and the server's decision
  carried in the action from `AugmentOnServer`. See [`hidden-information.md`](hidden-information.md).
- **Never read server-only state or config in an action's execution or a tick.** The client's copy has an empty or default
  value, so the copies diverge. Decide on the server, and carry the outcome in the action.
- **New hints** are a row in `TreasureHints.csv`, a `Hint` on a prop, and a run of the marking script; a different rule
  for marking tiles is a change to the script, to the bots' copy of the rule (`BotErrands.TryGetSeenLabel`) and to the
  test of the marks (`TreasureTests.EveryLayout_MarksEveryGrassTileNextToWaterOrAHintedProp`).

## Tests

- [`TreasureTests.cs`](../Backend/SharedCode.Tests/TreasureTests.cs) (shared-code unit tests): what clients never hold, refused
  and empty digs, a find on the server's copy, the finder's and another client's that agree, the schedule and a world that
  slept past it, and that every layout is marked as the rule says.
  [`TreasureLayoutTests.cs`](../Backend/SharedCode.Tests/TreasureLayoutTests.cs) covers how the layout sheet's `D:` tiles are
  read and checked.
- Browser tests: [`TreasureTests.cs`](../WebClient.Tests/TreasureTests.cs) for the player's side, and
  `TreasureAdminApiTests` and `DashboardTreasureTests` for the operators' ([`dashboard.md`](dashboard.md#tests)).
- A bot test watches bots buy shovels and find a treasure from its hint alone ([`bots.md`](bots.md#tests)).

## See also

- [`hidden-information.md`](hidden-information.md): keeping what clients can't see on the server.
- [`custody.md`](custody.md): why the world can check the digger's shovel itself.
- [`bots.md`](bots.md#treasure): how bots hunt a treasure from its hint.
- [`content-and-config-updates.md`](content-and-config-updates.md): layouts and config as data.
