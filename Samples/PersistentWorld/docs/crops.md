# Crops

A crop is a seed that an owner plants on their own allotment, which ripens after a configured time and is then harvested into
the owner's inventory. Crops grow whether or not anyone is in the world, including while the world isn't running at all. A
crop records when it was planted and when it will be ripe, and its stage is a pure function of those two times and the
moment asked about. Nothing actively ticks per crop, the world's save holds only the planting, and every copy of the world,
the server's and each client's, agrees on every crop's stage by computing it.

Allotments, which crops grow on, are in [`allotments.md`](allotments.md).

## What a seed grows into

The `Crops` sheet has one row per seed (`CropInfo` in [`Crops.cs`](../SharedCode/Farming/Crops.cs)): what a harvest gives
and how many, how long the seed takes to ripen, and the crop's art ([below](#how-the-client-draws-a-crop)). The row is what
makes an item type a seed, and the produce can be any item type. The sheet's columns are in
[`GameConfigSource/README.md`](../GameConfigSource/README.md#crops).

`Global.CropGrowingStages` is how many stages every crop is drawn in before it is ripe. The end-to-end tests' config override
makes the carrot ripen sooner ([`testing.md`](testing.md#short-timings)). The prices that make farming pay are the merchant's
([`merchant.md`](merchant.md)).

## A crop's state

Crops live in the world's model, `WorldModel.Crops` ([`WorldModel.cs`](../SharedCode/World/WorldModel.cs)), keyed by tile,
and only on owned allotments. They are saved with the world, sent to every client in it and checksummed. A `Crop` holds:

| Member | Holds |
| --- | --- |
| `Tile` | The tile it grows on. |
| `Seed` | The seed it was planted from, which is the key of its row in the `Crops` sheet. |
| `PlantedBy` | The player who planted it. |
| `PlantedAt` | When the world accepted the planting, in the world's model time. |
| `RipeAt` | `PlantedAt` plus the grow time that the config had at the planting. |
| `Produce`, `ProduceCount` | What the harvest gives, as the config had it at the planting. |

`Crop.Plant` fixes the ripening time and the harvest when the seed goes in, so a crop keeps what it was promised when a new
config is published ([`content-and-config-updates.md`](content-and-config-updates.md#how-a-running-world-takes-a-new-config)).

## How growth is computed

Three methods on `Crop` answer every question about growth, each for a moment `at`:

- `IsRipe(at)` is `at >= RipeAt`.
- `StageAt(config, at)` splits the grow time into `CropGrowingStages` equal parts. A growing crop is in stage
  `elapsed × stages / growTime`, rounded down, and a ripe one is in stage `CropGrowingStages`. With 3 stages and a grow time of
  90 seconds, a crop is in stage 0 for the first 30 seconds, stage 1 for the next 30, stage 2 for the last 30, and stage 3 once
  it is ripe.
- `NextStageAt(config, at)` is the moment the crop next looks different, or null once it is ripe. A client uses it to know when
  to look at the crops again.

The rules ask at the world's model time (`CurrentTime`), and the client draws at its drawing time, which follows the model
smoothly ([`client.md`](client.md)). On the server, model time follows real time: when a stopped world is loaded from
the database, the SDK moves its clock on to the present ([`worlds.md`](worlds.md#the-worlds-life)). So a world that nobody
has visited for a week starts with its crops exactly as ripe as they should be, with no catch-up step.

This is cheap and consistent for the same reason. The inputs are on the replicated model and the clock is the model's, so every
copy computes the same stage without any action on the timeline or any message on the network as crops grow, and a crop costs
nothing on the server between its planting and its harvest. It works because a crop's growth depends on nothing but time. A
game where something else affects growth, such as watering, would store what happened and when (the time of the last
watering, say), and still compute the stage from those times.

## Planting

`WorldPlantSeed` carries the seed and the tile; the server fills in the sender ([`FarmingActions.cs`](../SharedCode/Farming/FarmingActions.cs)).
`CropRules.WhyNotPlant` decides it, at the world's time. The seed must have a row in the `Crops` sheet, and the tile must be on
an allotment that the sender owns, with no crop on it. The character must be on the tile or next to it, the same reach as
picking up, and the inventory in custody must have the seed.

The planting takes one seed from the inventory in custody and adds the crop, in one step. When two plantings for the same tile
are on their way, the first to reach the world gets the tile and the other is refused.
Another player's client can't see the planter's belongings, so it skips the check on the seed and only adds the crop
([`hidden-information.md`](hidden-information.md)).

## Harvesting

`WorldHarvestCrop` carries only the tile. It needs a crop there that is ripe at the world's time, on the sender's allotment and
within the character's reach, and, where the belongings are visible, room in the inventory for the produce. It then removes
the crop and adds the produce to the inventory in custody, in one step.

The harvest checks the allotment's current owner rather than `PlantedBy`, and the two are always the same player: selling an
allotment clears its crops (`CropRules.ClearCropsOn`, called from `AllotmentRules.OnSoldGround`), so a crop never outlives its
planter's ownership.

## Offering planting and harvesting

The client works out what to offer with the same rules, on its own copy of the world at its drawing time
([`WorldView.razor`](../WebClient/Components/WorldView.razor), `UpdateFarming`); the world decides when the action arrives.

- **Planting** is offered from the inventory sheet, with a seed selected, as "Plant one". `CropRules.TryFindPlantTile` picks the
  tile underfoot if a seed can go there, and otherwise a free tile next to it, so a player can plant a row by stepping along
  it. Tiles of plantings that have been sent but not run count as taken, so a second tap plants on the next tile. The seed
  shows as "Planting…" until the world runs the planting or refuses it.
- **Harvesting** is offered as a pill for the player's own ripe crop in reach (`CropRules.TryFindOwnCropInReach`), and the map
  draws a ring under each crop the player could harvest from where they stand. That pill is the only way to harvest: tapping
  a crop's tile walks there like any other tap.
- **The allotment's sheet** says how many of its crops are ripe and growing, and when the next one ripens
  ([`allotments.md`](allotments.md#how-the-client-shows-it)).

## How the client draws a crop

`WorldView.UpdateCrops` turns each crop into a `MapCrop` with its stage at the drawing time. It goes through the crops only when
the world's model or the player's tile has changed, or a crop has reached its `NextStageAt`, so a world full of growing crops
costs nothing on the frames in between. The renderer ([`world-map.js`](../WebClient/wwwroot/js/world-map.js)) then picks the
sprite from the art pack by the crop's `Art`: a sprout for the first growing stage, the growing sprite for the later ones,
scaled up towards full size over the stages, and the ripe sprite once it is ripe. Which sprites those are is in the art
pack's [README](../GameAssets/Clearing/README.md#browser-use).

A crop with no `Art`, or whose sprite the pack doesn't have, is drawn with plain shapes, with one more pair of leaves per stage;
`CropGrowingStages` is limited to `SharedGameConfig.MaxCropGrowingStages` because that is what those shapes can still draw.
The config build tests check that every shipped crop has its `Art`, and that the pack has its sprites
(`GameConfigBuildTests`, `tools/GameConfigGen.Tests/`).

## Tests

- `FarmingTests` in `Backend/SharedCode.Tests/` (shared-code unit tests) and in `WebClient.Tests/` (browser tests).
- The bots farm too ([`bots.md`](bots.md#farming)).

## See also

- [`allotments.md`](allotments.md): the allotments that crops grow on.
- [`merchant.md`](merchant.md): the prices of seeds and produce.
- [`content-and-config-updates.md`](content-and-config-updates.md): what a published config changes for crops in the ground.
