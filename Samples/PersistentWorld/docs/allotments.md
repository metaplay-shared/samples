# Allotments

An allotment is a plot of land in a world that one player can buy and then farm. It is the sample's example of a player
owning a piece of a shared, persistent place, which needs two records: the world has to know who owns each of its
allotments, for its rules, its map and its admission of players, and the player has to know what they own in every world,
for the world list and a limit across the whole game. The two records live in different entities, and the sample keeps them
in step with no cross-entity transaction: a player buys or sells an allotment only from inside its world, while that world
has the player's belongings in custody ([`custody.md`](custody.md)), so a single world action changes both records at once.

## Allotments come from the map layout

A world's allotments are part of its map layout, from the `MapLayouts` sheet
([`content-and-config-updates.md`](content-and-config-updates.md),
[`GameConfigSource/README.md`](../GameConfigSource/README.md#map-layouts)). Each allotment tile is written `A:<label>`,
and all the tiles with the same label are one allotment ([`MapLayout.cs`](../SharedCode/World/MapLayout.cs),
`MapLayoutParser`):

- **The label is the allotment's identity** (`AllotmentId`). It doesn't depend on where the tiles are or on the order the
  allotments come in, so an allotment can be any shape, two allotments can touch, and one can even be in several pieces.
- **Labels are case-sensitive.** `north` and `North` are two allotments. Which characters a label may have is in
  [`GameConfigSource/README.md`](../GameConfigSource/README.md#map-layouts).

The config build refuses a `MaxPlayersPerWorld` below the allotment count of any layout, since the world keeps a place for
every owner ([below](#while-the-owner-is-away)).

Every rule that asks which allotment a tile is on goes through `MapLayoutInfo.TryGetAllotmentAt`. A world holds only its
layout's id (`WorldModel.LayoutId`) and reads the layout from the config, and its ownership record names allotments by
label. So **once a world uses a layout, the layout stays in the sheet and keeps every allotment's label**; the build
sees one version of the config at a time and can't check this.

## Two records of one ownership

| | The world's record | The player's record |
| --- | --- | --- |
| Member | `WorldModel.AllotmentOwners` ([`WorldModel.cs`](../SharedCode/World/WorldModel.cs)): label → `AllotmentOwnership` (owner, owner's name, when bought) | `Belongings.Allotments`: a list of `OwnedAllotment` (world id and label) |
| Where it lives | In the world's model: saved with the world, sent to every client in it, checksummed | In the player's belongings: at home in `PlayerModel.Belongings`, or in the custody of the world the player is in |
| Who relies on it | Admission (owners always get in), who may pick up from, plant on and harvest from an allotment, the map, the vacant count in the world's database row | The world list, which always includes the worlds where the player owns an allotment, and the game-wide limit on allotments |

Each side needs its own record because neither can cheaply ask the other. A world deciding who may pick up a stack can't ask
the owner's player entity, which may be offline, and a player building the world list can't ask every world. The world list
is read from the worlds' database rows ([`worlds.md`](worlds.md)), and the player's record names the worlds whose rows to fetch
by id.

**Both records change in one action.** While a player is in a world, the world has the player's belongings in custody, and
the allotment list is part of them. So `WorldBuyAllotment` takes the coins from the inventory in custody, adds the
`OwnedAllotment` to the belongings in custody and records the owner in `AllotmentOwners`, all in the same step on the world's
timeline; `WorldSellAllotment` does the reverse ([`AllotmentActions.cs`](../SharedCode/Allotments/AllotmentActions.cs)). The
belongings in custody are saved with the world's own state, so both halves go into the same save: a world that crashes
restarts from a save in which the two records agree. When the player leaves, the world's check-out carries the player's
record home.

**The game-wide limit is checked in the world.** The belongings in custody list the player's allotments in every world, so the
world compares their count with `MaxAllotmentsPerPlayer` in the same step as the purchase, without asking anything outside
itself.

The owner's name on the world's record is copied from the buyer's character at the purchase, and `WorldPlayerArrived` updates it
each time the owner arrives, so a renamed player's allotment shows the new name from their next visit.

## Buying

`WorldBuyAllotment` carries only the label; the server fills in the sender. `AllotmentRules.WhyNotBuy`
([`Allotments.cs`](../SharedCode/Allotments/Allotments.cs)) decides it, at the world's time. The allotment must be vacant, and
the buyer's character must stand on it or next to it. The buyer must own fewer than `MaxAllotmentsPerPlayerPerWorld`
allotments in this world, counted from the world's record, and fewer than `MaxAllotmentsPerPlayer` in all, and must have
`AllotmentPrice` coins. The limits and the prices are in the `Global` sheet
([`GlobalConfig.cs`](../SharedCode/GameConfigs/GlobalConfig.cs)).

Every allotment costs the same, whatever its size. World actions run one at a time on the world's timeline, so when two players
buy the same allotment, the first purchase to reach the world gets it, and the other is refused.

The game-wide limit and the coins are checked on the belongings in custody, which only the server and the buyer's own client
have. Another player's client runs only purchases that the server has accepted, so it skips those checks and changes only what
it can see: the owner and the ground on the allotment. This is the pattern every in-world action on belongings follows
([`hidden-information.md`](hidden-information.md)).

## Selling

`WorldSellAllotment` is refused unless the sender owns the allotment. An owner can sell from anywhere in the world,
although the client offers the sale only from the allotment's sheet. In one step the allotment loses its owner, what
lies on it counts as open ground from then on ([below](#what-lies-on-an-allotment)), the allotment leaves the belongings
in custody, and `AllotmentSalePrice` coins join the inventory in custody. The config build keeps the sale price below
the purchase price, so buying and selling again can't make coins.

## What lies on an allotment

An owned allotment protects what is on it, and a vacant one counts as open ground. Who may pick up a stack of items, and
whether it expires, depend on which of the two it lies on
([`inventory-and-outfit.md`](inventory-and-outfit.md#items-on-the-ground)), and crops grow only on owned allotments
([`crops.md`](crops.md)).

A change of owner has to move what lies there between these two regimes (`AllotmentRules`):

- **On a sale**, the stacks stay, and their expiry timers start again from the moment of the sale (`OnSoldGround` sets
  `GroundItem.ExpiryCountsFrom`), so a stack that lay there for a week doesn't vanish the instant the allotment is sold. The
  crops are lost (`CropRules.ClearCropsOn`), so the next owner starts with bare soil.
- **On a purchase**, stacks that expired while the allotment was vacant are removed first. They count as gone already, but the
  server removes expired stacks only every so often, and without this they would come back to life the moment the allotment
  had an owner again.

## While the owner is away

Nothing happens to an allotment while its owner is offline or in another world. It stays theirs, its crops keep growing
([`crops.md`](crops.md#how-growth-is-computed)), and what lies on it stays.

**Owners always get in.** The world's capacity rule admits an owner whatever the count, and keeps room for every owned
allotment ([`worlds.md`](worlds.md#capacity-owners-always-get-in)). The world list is built at home from the player's record,
so it always includes the worlds where the player owns an allotment, lists them first and never shows them as full to their
owner ([`worlds.md`](worlds.md#finding-a-world-the-world-list)).

**An allotment is never taken back.** To keep the sample simple, only the owner's own sale ends an ownership. That includes
an allotment in a world whose database row is gone: an operator's release brings the player's belongings home
([`custody.md`](custody.md)), and the entry for that world stays in the player's record and counts against the game-wide
limit. A real game with scarce land might reclaim the allotments of owners who have been gone a long time. That changes both
records, and the player's record is at home in the player's entity while they are away, so the world would have to tell the
player's actor and keep trying until it answers, as custody's deliveries do.

## How the client shows it

- **The map** ([`world-map.js`](../WebClient/wwwroot/js/world-map.js)) draws allotment tiles as soil, with a different edge
  around a vacant allotment, the player's own and someone else's, so a taken allotment reads as taken even with its sign out
  of view. Each owned allotment has a sign with the owner's name over it.
- **The allotment pill and sheet** ([`AllotmentPanel.razor`](../WebClient/Components/Allotments/AllotmentPanel.razor)) show
  while the character is on or next to an allotment (`MapLayoutInfo.TryGetAllotmentInReach`). A vacant allotment's Buy button
  is disabled with the reason from `WhyNotBuy`, run on the client's copy at its drawing time, so it states the same rule the
  world will apply. Selling asks for a confirmation first.
- **Pending changes.** After the tap the sheet says "Buying…" or "Selling…" until the world's answer arrives through the world
  client's listener (`OnAllotmentBought`, `OnBuyRefused`, `OnAllotmentSold`, `OnSaleRefused`); a refusal shows as a note over the
  map ([`WorldView.razor`](../WebClient/Components/WorldView.razor)).
- **"My allotment"** pans the map to the player's allotment in this world
  ([`MapAllotments.cs`](../WebClient/Components/Map/MapAllotments.cs)).

Operators see both records in the LiveOps Dashboard: a world's page lists its allotments and their owners, and a player's page
lists what the player owns ([`dashboard.md`](dashboard.md)).

## Tests

- `AllotmentTests` (shared-code unit tests, `Backend/SharedCode.Tests/`).
- `AllotmentsTests` and `DashboardPlayerAllotmentsTests` (browser tests, `WebClient.Tests/`).
- The bots buy allotments and farm them ([`bots.md`](bots.md#farming)).

## See also

- [`crops.md`](crops.md): what grows on an allotment.
- [`custody.md`](custody.md): why the world can change the player's record of their allotments.
- [`worlds.md`](worlds.md#capacity-owners-always-get-in): the room a world keeps for every owner.
