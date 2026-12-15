# Content and config updates

The game's content is data. The map layouts, item types, crops, props, the merchant's prices, the treasure's contents and
the parts that new worlds are named from are CSV sheets in [`GameConfigSource/`](../GameConfigSource/README.md), which
[`tools/GameConfigGen`](../tools/GameConfigGen/Program.cs) builds into a game config archive. A designer adds a crop or
draws a new map without touching code, and an operator publishes a new config to a running game from the LiveOps
Dashboard.

The interesting part in a game of persistent shared worlds is what a publish does to a world that is running. A player's
session takes the new config when it starts. A world, though, is a long-running entity with many players in it, and it runs
on the config that was active when it started, not on its players' sessions' configs. This doc covers how the content is
shaped as data and checked as it is built, and how a running world takes up a new config. It restarts onto the new config
within seconds. Until then, a player who has an item type that the world's config doesn't have can't join the world.

The sheets are CSV files in the repo rather than a Google Sheet, so that a clean checkout builds with no credentials or
shared spreadsheet to set up. How each sheet is written is in [`GameConfigSource/README.md`](../GameConfigSource/README.md).

## The content

Each `[GameConfigEntry]` of [`SharedGameConfig.cs`](../SharedCode/GameConfigs/SharedGameConfig.cs) is built from the sheet of
the same name:

| Sheet | What it holds | Config class | Topic |
| --- | --- | --- | --- |
| `Global` | One-of-a-kind tunables: the world's player limit, prices, timings, chat's limits, the coin's and the shovel's item types | [`GlobalConfig.cs`](../SharedCode/GameConfigs/GlobalConfig.cs) | |
| `MapLayouts` | The maps, drawn as grids, one cell per tile | [`MapLayout.cs`](../SharedCode/World/MapLayout.cs) | [`worlds.md`](worlds.md), [`allotments.md`](allotments.md) |
| `Props` | Obstacles drawn as one sprite over several tiles | [`MapProps.cs`](../SharedCode/World/MapProps.cs) | |
| `WorldNames` | The word parts that new worlds are named from | [`WorldNames.cs`](../SharedCode/World/WorldNames.cs) | [`worlds.md`](worlds.md) |
| `ClothingSlots`, `ItemCategories`, `Items`, `StarterKit` | The item types, where garments are worn, how players see items grouped, and what a new player starts with | [`ItemConfig.cs`](../SharedCode/Items/ItemConfig.cs), [`ClothingSlots.cs`](../SharedCode/Appearance/ClothingSlots.cs), [`ItemCategories.cs`](../SharedCode/Items/ItemCategories.cs) | [`inventory-and-outfit.md`](inventory-and-outfit.md) |
| `Crops` | What each seed grows into, and how long it takes | [`Crops.cs`](../SharedCode/Farming/Crops.cs) | [`crops.md`](crops.md) |
| `MerchantPrices` | What the merchant sells and buys, and for how much | [`MerchantPrices.cs`](../SharedCode/Merchant/MerchantPrices.cs) | [`merchant.md`](merchant.md) |
| `TreasureHints`, `TreasureContents` | The hint text for each kind of treasure tile, and what a treasure holds | [`TreasureConfig.cs`](../SharedCode/Treasure/TreasureConfig.cs) | [`treasure.md`](treasure.md) |

A new entry needs a sheet of its own, or the build stops. The build tool names the missing file.

### Sheets in the designer's shape

A sheet is written in the shape a designer thinks in, and the build turns it into the shape the game reads. The clearest case
is the map. `MapLayouts` is written as the map itself: one sheet row per map row, one tile code per cell. A layout's
allotments, its treasure tiles and its props are tiles in that grid: `A:<label>`, `D:<label>` and `#:<prop>`. So there is no
second description of the map, such as a list of allotment rectangles, to keep in step with the drawing. The SDK reads each
layout's rows into a `MapLayoutSourceItem` (the entry's `[GameConfigEntryTransform]`), and `MapLayoutParser` builds from them
the `MapLayoutInfo` that the game uses: the tiles, the allotments, the merchant's place, the spawn point, the props and the
server-only treasure spots.

The parser reports the problems it finds to the build log, naming the cell, such as an allotment that can't be walked to from
the spawn point.

### References between rows

When one config row names another, such as a crop's produce or a garment's slot, the member is a `MetaConfigId<TInfo>`, and
code resolves it with `GetItem(config)`. The SDK's build checks that each one names a row that the config has, before any of
the game's checks run, so the game has no existence checks of its own. A library keyed by another library's ids, such as
the starter kit, the crops or the merchant's prices, has that key member itself as the `MetaConfigId`, with `ConfigKey`
reading its id (`StarterKitItem`, `CropInfo`).

State that outlives a config keeps plain string ids instead: `PlayerModel`, `WorldModel`, actions and messages hold
`ItemTypeId`, `ClothingSlotId`, `MapLayoutId` and so on. A saved player or world may meet a different config the next time
it loads, so it can't hold a reference that only one config can resolve.

`ItemTypeId` also carries `[MetaFormConfigLibraryItemReference(typeof(ItemInfo))]`, so a dashboard form that takes an item
type, such as a mail's attachments, offers the config's item types to pick from ([`dashboard.md`](dashboard.md)).

### Validation

[`SharedGameConfig.Validation.cs`](../SharedCode/GameConfigs/SharedGameConfig.Validation.cs) holds the game's own checks,
which `BuildTimeValidate` runs after the SDK's. Each reports an error naming the sheet, the row and the column. The checks
hold the config to what the code relies on, and catch the failures that would otherwise show up as a screen that looks fine:

- **Ranges and bounds**, such as a crop's grow time, and chat and trading limits within the sizes the client and the model
  are built for.
- **Rules between rows.** For example, `MaxPlayersPerWorld` is at least the allotment count of every layout, because a world
  keeps a place for every owner, and the merchant can't be used to make coins by buying and selling again.
- **Art ids.** An item's art must be a well-formed art pack id. The build doesn't read the art pack, so whether the pack has
  that art is checked by `GameConfigBuildTests`, against the pack's manifest.

The SDK's validators only report, so the build tool refuses to write an archive whose report has an error-level message
(`ArchiveIsClean`), and exits non-zero. `--dry-run` runs the same build and writes nothing.

### Server-only content

Secret content must never reach a client, because a client could read it: the treasure's contents, the tiles where a treasure
can be buried, and the burial interval. These members are `[ServerOnly]`.

The build writes two archives. The server's [`StaticGameConfig.mpa`](../Backend/Server/GameConfig/) is complete. The client's
built-in `WebClient/wwwroot/Assets/SharedGameConfig.mpa` has the server-only members stripped, as a live server strips them
from the config it hands out ([`client.md`](client.md#the-built-in-game-config-archive)). How the treasure keeps its
secret in the world is in [`treasure.md`](treasure.md) and [`hidden-information.md`](hidden-information.md).

## Which config each side runs with

A server takes the archive in its image into use the first time it starts with it, which is the SDK's default for a built-in
config. So deploying a server with a rebuilt archive updates the config. Between deploys, an operator publishes a new archive
from the LiveOps Dashboard; the build tool doesn't publish ([`GameConfigSource/README.md`](../GameConfigSource/README.md#the-over-the-air-demo)).
From then on, the sides take the new config at different moments:

| Side | Runs with | Takes a new config |
| --- | --- | --- |
| A player's session (`PlayerModel`) | The active config, with the player's experiment variants | As the next session starts |
| A world (`WorldModel`) | The active config's baseline, with no experiments, as the actor started | By restarting, within seconds ([below](#how-a-running-world-takes-a-new-config)) |
| A client in a world | The world's config, which the SDK's client downloads with the world's state | As it enters the world again |

Every in-world feature reads the world's config (`WorldModel.SharedConfig`), and the client in a world shows its values from
the same config, so the player and the world always agree on a price. The other side of this is that experiments don't reach
into worlds: a variant of an in-world value, such as `AllotmentPrice`, has no effect there. A real game that wanted to test
in-world prices would need the world to apply each player's variant itself.

## How a running world takes a new config

A world runs with the config that was active when its actor started. Every few seconds, on a timer, `CheckConfig` in
[`WorldActor.Config.cs`](../Backend/Server/World/WorldActor.Config.cs) compares the active config's baseline id with the world's
own. When they differ, the world restarts:

1. It kicks each player's session in it (`InternalWorldConfigRestartKick`), which
   [`SessionActor`](../Backend/Server/Session/SessionActor.cs) ends with the SDK's "game config updated" reason.
2. It shuts down, with a final save.
3. The players' clients show the SDK's maintenance dialog, with a Reconnect button
   ([`client.md`](client.md#connection-handling)).
4. Reconnecting starts a new session with the active config, and the rejoin (`PlayerModel.WorldToRejoin`) takes the player
   back into the world, which starts again on the active config.

A restart is the simplest way for a world to take up a new config, and it needs no code for moving a running model between
configs. It costs the players in the world a reconnect. A real game might want to wait for the players to drain before
restarting the world. The sample leaves that out to keep things simple.

**Belongings are safe across the restart.** The sessions ending makes the world check out its players' belongings, as
any session ending does ([`custody.md`](custody.md)). A check-out that isn't delivered before the actor stops is
recorded in the world's final save, and the world delivers it again when it next starts. A player's actor wakes the
world for that by poking it for the belongings, as it does when the player's next session starts.

**What a world keeps from its old config.** Most of a world's state is ids and counts, and the world reads names, prices and
rules from its current config. Some values are fixed when something happens, so a new config changes them only for what comes
after:

- A crop stores its ripe time, its produce and its produce count as it is planted (`Crop.Plant` in `Crops.cs`), so a new grow
  time or harvest applies only to new plantings. Its number of stages and its art come from the current config, since they
  only affect how it looks.
- A buried treasure stores its contents as it is buried (`TreasureSecrets.Contents`).
- A world's layout and name are picked as it is created ([`WorldCreation.cs`](../Backend/Server/World/WorldCreation.cs)). It
  keeps the layout for good, and its record of owners names their allotments by label.

## An item type that the world doesn't know

For a few seconds after a publish, players' sessions can be on a newer config than a running world. It's rare, but a player
may then hold an item type that only the newer config has, for example from a mail, or as a new player whose starter kit has
it. The world can't take such belongings: its own state, and every client's copy of it, would then name a type that its
config can't describe.

So the world checks every check-in against its config before it accepts it (`CustodyRules.DecideCheckIn`, in
[`CustodyRules.cs`](../SharedCode/Custody/CustodyRules.cs)). A check-in with an item type that the config doesn't have, or with
a garment that the config doesn't let be worn where it is (`Belongings.TryFindUnknownItemType`), is refused as `UnknownItems`.
The belongings come home with the answer, and the player's actor takes the session out of the world and fails the join as
`WorldJoinFailure.WorldUpdating`. The world list tells the player that the world is updating, and by the time they try again,
it has restarted onto the new config.

Because of this check, a world's custody holds only item types that its config has. A world's own state gets item types only
from belongings in custody (a dropped stack, the merchant's second-hand stock) and from its config (a crop's produce, a
treasure's contents), so it never names an unknown type either, and no in-world feature has to handle one.

The other direction needs no check. A player whose session started before the publish can leave a world already on the newer
config with a new item type. At home, the inventory may hold any type. The home screen lists only the types that the player's
config has ([`HomeInventory.cs`](../WebClient/Components/Items/HomeInventory.cs)), so the new item shows from the next session on.

## What isn't supported

The game doesn't support removing an item type from a published config, or changing an item type in a way that existing
items can't follow, such as a garment that is no longer clothing, or that belongs in another slot. It has no code for
either, and the build can't catch them, because it sees one version of the config at a time. The same goes for removing a clothing slot that outfits
use, removing a layout that a world uses, and removing or relabelling an allotment of one.

What a removal should mean is a design decision for a real game. The simplest is to retire a type rather than remove it:
keep it in the config and stop handing it out (from the merchant, treasures and the starter kit), which needs no code.
Otherwise a game can migrate the items, converting or refunding each one wherever it is, or tolerate unknown types as inert
items that every feature then has to handle. Adding item types, crops, layouts and props is supported, and so is changing
names, icons, prices and timings.

## Tests

- **The build.** `GameConfigBuildTests` ([`tools/GameConfigGen.Tests/`](../tools/GameConfigGen.Tests/)) checks:
  - that the sheets build clean;
  - that the committed archives match a fresh build, item by item, both halves of the server's;
  - that each kind of content error stops the archive, references to unknown rows included;
  - that the art the config names is in the art pack.

  `MapLayoutTests` and `ShippedLayoutTests` in `Backend/SharedCode.Tests/` test the map parser and the shipped layouts.
- **Unknown item types.**
  - `CustodyTests` (`Backend/SharedCode.Tests/`) tests the world's refusal of unknown items and of garments worn in the wrong slot.
  - `PlayerCustodyRulesTests` checks that the belongings come home and that the join fails as "updating"
    (`ACheckInRefusedForUnknownItems_ComesHome_AndTheJoinFailsAsTheWorldIsUpdating`).
  - `WorldListNotesTests` tests the note.
- **The restart.** `WorldConfigRestartTests` (E2E) publishes the active config again through the admin API
  (`AdminApi.PublishTheActiveConfigAgainAsync`). It sees the world restart with a player in it, the maintenance dialog, and
  the Reconnect taking the player back in with their belongings. A publish of identical content makes a new config, so the
  world restarts while the rest of the suite keeps its values. The test is `[NonParallelizable]`, since a publish restarts every
  running world on the server.
- **Short timings.** The E2E harness runs its server on a variant of the config with short timings, built from the sheets with
  `GameConfigSource/E2EOverrides/` laid over them ([`testing.md`](testing.md#short-timings)). Tests read values from the config
  rather than restating them ([`testing.md`](testing.md#expectations-from-the-config)).

## See also

- [`GameConfigSource/README.md`](../GameConfigSource/README.md): how each sheet is written, and the rules the build checks.
- [`worlds.md`](worlds.md#the-worlds-life): a world's life, which a new config restarts.
- [`custody.md`](custody.md): the check-ins and check-outs that carry the belongings across the restart.
