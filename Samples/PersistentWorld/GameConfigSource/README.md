# Game config sources

Every designer-tunable value in the game, one CSV file per game config entry. The build reads them into a
config archive, which reaches players when an operator publishes it from the LiveOps Dashboard, with no client build or
server restart, or when a server is deployed with it. See [`../docs/content-and-config-updates.md`](../docs/content-and-config-updates.md)
for the structure and [`../AGENTS.md`](../AGENTS.md) for the commands.

```bash
dotnet run --project tools/GameConfigGen                            # build both archives
dotnet run --project tools/GameConfigGen -- --dry-run               # build and validate, write nothing
dotnet run --project tools/GameConfigGen -- --print Backend/Server/GameConfig/StaticGameConfig.mpa

# Build a variant somewhere else — a what-if, without touching the committed archives. Every path is taken
# relative to the repo root, wherever the command was run from.
dotnet run --project tools/GameConfigGen \
    -- --sources /tmp/experiment --static /tmp/static.mpa --shared /tmp/shared.mpa

# The E2E suite's variant: these sheets with E2EOverrides/ laid over them. Never the committed archives, so it needs
# --static, and it writes the client's copy only if --shared names one.
dotnet run --project tools/GameConfigGen -- --overrides GameConfigSource/E2EOverrides --static /tmp/e2e/StaticGameConfig.mpa
```

**A validation error fails the build.** No archive is written and the command exits non-zero, with the
library, the row and the member named. That holds for both kinds of check: a parse failure throws, and the
SDK's own item validators only report into the build report — the command refuses to write an archive
carrying an error either way. `--dry-run` is the form to run in CI. The ranges that values are checked against are in
`SharedCode/GameConfigs/SharedGameConfig.Validation.cs` and the validators it calls, and an error names the limit broken.

**A cell that names a row of another sheet is a reference, which the build checks.** An item type in the starter kit,
the crops, the merchant's prices and the treasure's contents, the `ShovelItem`, an item type's `Category`, a garment's
`ClothingSlot`, a layout's `D:<label>` and `#:<prop>` tiles and a prop's `Hint` all name a row elsewhere. A name that the
other sheet doesn't have fails the build before any other check runs, with a message such as `Encountered a
MetaConfigId<ItemInfo> reference to unknown item 'golden-carrot' in 'golden-carrot' (type StarterKitItem)`: the unknown
name, then the row that names it (for `Global.csv` or `TreasureContents.csv`, the sheet).

**A duration is written with its units**, such as `30m`, `24h`, `1d 12h` or `1.5s`: days `d`, hours `h`, minutes `m`
and seconds `s`, and only the seconds may have a fraction. The build's error messages write durations the same way.

## The files

The file name is the entry name declared in `SharedCode/GameConfigs/SharedGameConfig.cs`, and that is not a
convention but the mechanism: the build asks its source for one sheet per declared entry. **Adding an entry
means adding its sheet**, or the build fails — `EveryConfigEntryHasASheetBehindIt` in
`tools/GameConfigGen.Tests/` says so in one line rather than leaving it to a stack trace.

| File | Holds |
|---|---|
| `Global.csv` | Game-wide tunables, one per row: the world player limit, the allotment limits, the walking speed, how long items on open ground last (`GroundItemLifetime`), the most item stacks one world's ground holds (`MaxGroundItemsPerWorld`), what an allotment costs and sells back for (`AllotmentPrice`, `AllotmentSalePrice`, which must be lower), the coin's item type (`CoinItem`), how many stages every crop grows in before it is ripe (`CropGrowingStages`; see [crops](#crops)), and chat's limits: the longest message (`ChatMaxMessageLength`), how many recent messages a world keeps (`ChatRecentMessages`), and how fast one player can send them (`ChatMessagesPerMinute`, in runs of up to `ChatBurst`). **Varying `AllotmentPrice` in an experiment has no effect:** the world charges it, and a world runs on the baseline config, as the SDK's multiplayer entities don't take part in player experiments. Trading: how long Confirm stays off after either side of a trade changes their goods (`TradeConfirmDelay`; only the client keeps to it, from the world's config), how long a declined or cancelled proposal holds its proposer off asking the same player again (`TradeProposalCooldown`), and how many item types a trader's goods can hold (`TradeGoodsMaxItemTypes`), which bounds the size of a trade that every client in the world keeps a copy of. The merchant's handout: how many coins it gives (`MerchantHandoutCoins`), the most coins a player may hold and still claim it (`MerchantHandoutMaxCoins`, "almost no coins", below the handout), and how long must pass between two claims (`MerchantHandoutCooldown`); see [the merchant's prices](#the-merchants-prices). Buried treasure: the shortest time from one treasure being found or removed until the next is buried (`TreasureBurialInterval`), the most time added to it at random (`TreasureBurialSpread`), both **server-only** (clients don't get them), how long a player waits between digs (`TreasureDigCooldown`), and the item type a player digs with (`ShovelItem`); see [buried treasure](#buried-treasure). The merchant's stock: the most of one item it holds (`MerchantStockMax`); see [the merchant's prices](#the-merchants-prices). |
| `MapLayouts.csv` | The hand-made map layouts, one item per layout, written as the map itself (below): `Meadow`, `Lakeside` and `Hollow` ([the layouts](#the-layouts)) |
| `WorldNames.csv` | The word parts new worlds are named from: `Starts[]` and `Ends[]`, one part per cell across the row ("Fern" + "hollow" makes "Fernhollow") |
| `ClothingSlots.csv` | The clothing slots, where on the character a garment is worn, one per row from head to feet ([clothing slots](#clothing-slots)) |
| `ItemCategories.csv` | The item categories that players see item types under, one per row in the order of the merchant's groups ([item categories](#item-categories)) |
| `Items.csv` | Every item type, one per row (below) |
| `StarterKit.csv` | The items a new player starts with: `Item #key` (an item type's id) and `Count`, one row per item type. The kit's coins are a row like any other, of the coin item type. `Wear` (`true`, or empty) makes a clothing row start worn: one of it goes in its slot and the rest of the count in the inventory. At most one worn row per slot, and only on an item type with a `ClothingSlot` |
| `Crops.csv` | What each seed grows into, one row per seed (below) |
| `MerchantPrices.csv` | What the merchant sells and buys, and for how many coins, one row per item type (below) |
| `Props.csv` | The props, obstacles such as a boulder or a big tree that a layout draws as one sprite over their tiles, one row per prop ([props](#props)) |
| `TreasureHints.csv` | The hint text of each label a layout's treasure tiles (`D:<label>`) write: `Label #key` and `Text` ("next to a rock"), which reads after "buried" in the hint (below) |
| `TreasureContents.csv` | What a buried treasure holds, written across the `Value` span: `Entries[].Item`, `Entries[].Min` and `Entries[].Max`, one column per item type. **Server-only**: clients never get it (below) |

## Item types

| Column | Holds |
|---|---|
| `Id #key` | The item type's id. Permanent: saved state stores it, for example in inventories, outfits, dropped items and crops. Written in lower case with hyphens; the garments use the art pack's names (`straw-hat`). |
| `DisplayName` | The name players see ("Carrot seeds"). No two item types share one, ignoring case. |
| `Category` | The id of the category in `ItemCategories.csv` that players see the item type under, such as `seeds` ([item categories](#item-categories)): the inventory shows the category's name in the item's details, and the merchant's sheet lists its items in groups by category. Required. It is only a label, and does nothing else (below). |
| `Icon` | What the client draws for the item when it has no `IconArt`: a short string, usually one emoji (🥕). Required even with `IconArt`, as the fallback where art isn't drawn (the LiveOps Dashboard). The file is UTF-8, so emoji can be typed straight in. |
| `ClothingSlot` | The id of the slot in `ClothingSlots.csv` that the item type is worn in, such as `head` ([clothing slots](#clothing-slots)), which makes it clothing. Empty for an item type that isn't worn. |
| `ClothingArt` | Required with a `ClothingSlot`, and refused without one: the garment's id in the art pack (`GameAssets/Clearing/manifest.json`, whose assets are `<ClothingArt>.<direction>`), such as `straw-hat`. Lower-case letters, digits and dashes. A unit test checks that the pack has it in all four directions and in the same slot. |
| `IconArt` | Optional, for any item type: the item's icon in the art pack, which the client draws in place of `Icon` in every item list and on the map. `straw-hat` is the pack's `icon.straw-hat` (`icons/straw-hat.webp`). Same characters as `ClothingArt`. The pack makes an icon for every garment, named like the garment, and one for every produce and seed: the harvested produce on its own, so that it never looks planted, and a seed packet showing it (`carrot`, `carrot-seeds`). A unit test checks that the pack has every one. |

**What an item can be used for comes from the rest of the config**, not from its category:

- An item type with a `ClothingSlot` is clothing, which players wear in that slot.
- An item type with a row in `Crops.csv` is a seed, which players plant ([crops](#crops)).
- The coin and the shovel are the item types that `Global.csv`'s `CoinItem` and `ShovelItem` name. The coin is an item like
  any other, held, dropped and picked up as one; the client pins it to the inventory's first slot and shows its count in the
  top bar. The shovel digs for treasure, and digging doesn't use it up.

Any combination of these that works is allowed: a seed can grow into a pair of trousers, a garment can be planted, and the
merchant can sell produce.

**The build refuses** an item type with no name, no category, no icon or a duplicated id or name, a `Category` that
`ItemCategories.csv` doesn't have, an `IconArt` that isn't an art pack id, a `ClothingSlot` without a `ClothingArt` or a
`ClothingArt` without a `ClothingSlot`, a `ClothingSlot` that `ClothingSlots.csv` doesn't have, a starter kit that wears
an item type without a `ClothingSlot` or two garments in one slot, a starter kit row naming an item type `Items.csv`
doesn't have, and a starter kit count, a `GroundItemLifetime` or a `MaxGroundItemsPerWorld` out of range.

**An item type is never removed once published, or changed so that the items of it that players already have can't be
what they are** (a garment that loses its `ClothingSlot`, or gets another one, while players wear it). Players' inventories
and outfits, a world's ground, crops and merchant stock, and buried treasures all store item types by id, and the game
assumes this rather than handling it: it has no code for an item type that the config doesn't have. The build can't check
it, since it sees only one version of the config at a time. Adding item types is fine.
[`docs/content-and-config-updates.md`](../docs/content-and-config-updates.md#what-isnt-supported) says what a real game
would have to decide instead.

## Item categories

`ItemCategories.csv` has one row per category, in the order of the merchant's groups:

| Column | Holds |
|---|---|
| `Id #key` | The category's id, which an item type's `Category` names, written in lower case (`seeds`). Saved state doesn't store it, so it can be changed along with the `Category` cells that name it. |
| `DisplayName` | The category's name, as players see it ("Seeds"): in the inventory's item details, and as the heading of its group on the merchant's sheet. Short, so that the heading fits on one line on a phone. |

**The merchant's Buy, Sell and Second-hand tabs list their items in groups by category**, in this sheet's order, and
within a group in the order of `Items.csv`. The shipped categories are `produce`, `seeds`, `tools`, `clothing` and `money`,
in that order: the produce comes first, so that a player selling a harvest sees it at the top of the Sell tab, and then
what the merchant sells.

**The build refuses** a category with no `DisplayName`, or with one too long. It accepts a category that
no item type is in, and two categories with the same name.

## Clothing slots

`ClothingSlots.csv` has one row per slot, in the order the wardrobe lists them, from head to feet:

| Column | Holds |
|---|---|
| `Id #key` | The slot's id, which a garment's `ClothingSlot` names. It is also the slot's name in the art pack: the layer its garments are drawn in (the manifest's `layerOrder`), and the `slot` of each garment's art. Lower-case letters, digits and dashes. Permanent: outfits store it. |
| `DisplayName` | The slot's name in the wardrobe ("Head"). |
| `EmptyText` | What the wardrobe shows in the slot when nothing is worn there: the base character's own art in that place ("Plain gown", "Plain shoes"), or "Nothing". |

The slots are `head`, `top`, `bottom` and `feet`. A new slot needs a layer of its own in the art pack, and garments drawn
for it.

**The build refuses** a config with no slots, a slot id that isn't an art pack id, and a slot with no `DisplayName` or
`EmptyText`. A unit test checks that every slot is a layer in the art pack's manifest.

**A slot is never removed once published**, for the same reason as an item type: players' outfits store the slot each
garment is worn in, and the game has no code for a slot that the config doesn't have.

## Crops

| Column | Holds |
|---|---|
| `Seed #key` | The item type that is planted. A row here is what makes an item type a seed, and being the key, each seed has one crop at most. |
| `Produce` | The item type that harvesting the ripe crop gives, which can be any item type. |
| `ProduceCount` | How many of it one harvest gives. |
| `GrowTime` | How long a planted seed takes to ripen, in real time. |
| `Art` | The crop's art in the clearing art pack (`GameAssets/Clearing`): `carrot` draws it with `crop.carrot-growing` and `crop.carrot-ripe`, after `crop.carrot-sprout` if the pack has one and the shared `crop.sprout` otherwise. Empty, or art the pack doesn't have, draws it with plain shapes. |

**Every crop grows in the same stages**, as many as `Global.csv`'s `CropGrowingStages`, each an equal part of its grow
time. The client draws the first stage with the sprout, the others with the growing sprite, and the ripe crop with the ripe
sprite.

**A crop keeps what it was promised.** Its grow time and harvest are fixed when it is planted, so changing a row only
affects seeds planted from then on, and removing one leaves crops already in the ground growing as they were.

**The E2E tests don't grow crops at these speeds.** Their stack's config makes the carrot ripen in seconds (see
[the E2E overrides](#the-e2e-overrides)), so a crop's `GrowTime` here is free to be whatever the game wants.

**The build refuses** a count, a grow time or a `CropGrowingStages` out of range, and a second row for one seed.
`GameConfigBuildTests` fails a crop with no `Art`, or whose art lacks its growing or ripe sprite in the art pack's
`manifest.json`.

## The merchant's prices

| Column | Holds |
|---|---|
| `Item #key` | The item type. Every item type but the coin has a row, since the merchant buys them all. One row per item type. |
| `BuyPrice` | What a player pays for one, in coins; blank if the merchant doesn't sell it. Any item type may have one: the shipped sheet sells seeds, the shovel and clothes. |
| `SellPrice` | What the merchant pays a player for one, in coins, below the `BuyPrice` if there is one. Required on every item type but the coin, and refused on the coin. |
| `SecondHandPrice` | What a player pays for one bought second-hand, out of the merchant's stock, in coins, at least the `SellPrice`; blank if what the merchant buys of it isn't stocked. Only on a row with a `SellPrice` and no `BuyPrice`. |

**A blank price means that the merchant doesn't trade the item type in that way.** It leaves the price null in the config,
not 0, and a price of 0 is refused.

**What the merchant always sells, and what it stocks.** A row with a `BuyPrice` is an item the merchant *always sells*:
its supply is unlimited, so it has no stock, and a `SecondHandPrice` there is refused. A row with a `SellPrice` and a
`SecondHandPrice` is an item the merchant *stocks*: what players sell it goes into the world's stock, up to
`Global.MerchantStockMax` of each item, and other players buy it second-hand from there, on the merchant's Second-hand
tab, at the `SecondHandPrice`. Once an item's stock is full the merchant still buys it, and the excess isn't stocked. A row
with a `SellPrice` and no `SecondHandPrice` is bought and never stocked. The second-hand price is at least the sell price, so
selling and buying straight back can't make coins. Buying second-hand costs more than growing it oneself, but saves the
wait. Like the other prices, the second-hand prices come from the world's baseline config, so an experiment doesn't change
them.

**The prices are balanced against farming** (`Crops.csv`), the allotment and the starter kit. The aim is a cycle of buying
seeds, growing them and selling the harvest that always pays, but slowly. The longer a crop takes, the more it pays per
seed: a player who comes back later is paid for waiting, and one who stays can keep replanting a quick crop for a thin
margin, so a quick crop isn't also the best one. The pink flower, quick and paying well, is the exception: a real game
would balance its crops more carefully than the sample does. A new player's first harvest of the starter seeds sells for
well over what the allotment cost.

**The shovel is cheap**, within reach of a new player who has bought an allotment with the starter kit's coins, and one
treasure's coins alone pay it back.

**Clothes are what coins buy beyond farming**, so they are priced as something to save up for, around an allotment's price
or a few harvests. A recolour of a starter garment costs no more than a new shape for the same slot, and the most detailed
garment costs the most. None is within a new player's reach once the starter kit's coins have bought an allotment, so farming comes
first.

**The merchant buys everything but the coin.** What it also sells it buys back for half its price, rounded down. Half keeps
a round trip a clear loss, so buying and selling back can't make coins (the build requires a `SellPrice` below the
`BuyPrice`), while still giving something back for what a player no longer wants. A seed sells for far less than its
harvest, so planting always beats selling. The garments the merchant doesn't sell, the starter kit's and the blue cap, sell
for what their recolours do, and the straw hat, which has none, for what a cap does. The starter kit's garments are worn, so a new player would have to take them off to sell
them; that comes once per player, so it is no coin tap. Produce keeps its own prices (above).

**The handout** (`Global.csv`) is `MerchantHandoutCoins`, for a player holding at most `MerchantHandoutMaxCoins`, once per
`MerchantHandoutCooldown`, whatever else they hold: enough to buy an allotment and a seed again. "Almost no coins" is below
the cheapest seed, so a player who can still buy one can't claim it.

**Varying the merchant's prices or its handout in an experiment has no effect:** the world prices each order and pays
the handout from its own config, which is the baseline, as the SDK's multiplayer entities don't take part in player
experiments, and the merchant's panel shows them from that same config.

**The build refuses** a price for an item type `Items.csv` doesn't have, a row with neither price, a price out of range, an
item type other than the coin with no `SellPrice`, a `SellPrice` on the coin, an item bought back for no less than it sells
for, a `SecondHandPrice` on a row without a `SellPrice` or with a `BuyPrice`, or below the `SellPrice`, a merchant that
sells no seeds (item types with a crop), handout values out of range, a `MerchantHandoutCoins` below the cheapest seed, a
`MerchantHandoutMaxCoins` that isn't below both the handout and the cheapest seed, and a `MerchantStockMax` out of range.

## Map layouts

`MapLayouts.csv` holds every layout, one after another. A layout takes one sheet row per map row, and the
sheet looks like the map: **one cell per tile**, holding a tile code.

| Column | Holds |
|---|---|
| `Id #key` | The layout's id, on its first row only; the rows after it with an empty id are its further map rows. Permanent: a world keeps its layout for good, so a changed map is a new layout with a new id. |
| `Rows[].Tiles[0]`, `Rows[].Tiles[1]`, … | One tile per cell, left to right. The map is as wide as the layout has tile columns, and as tall as it has rows. |

| Code | Tile | Walkable |
|---|---|---|
| `.` | Grass | yes |
| `_` | Path (looks different, otherwise grass) | yes |
| `A:<label>` | Allotment soil, part of the allotment `<label>` (below) | yes |
| `D:<label>` | Grass a treasure can be buried on; `<label>` names its hint in `TreasureHints.csv` ([buried treasure](#buried-treasure)). Drawn as plain grass | yes |
| `S` | The spawn point, where arriving players stand; a grass tile | yes |
| `#` | An obstacle. Every tile of a prop's footprint other than its top-left one is written `#`, and is drawn as part of the prop. Any other `#` is the wooded mountainside around the clearing, drawn with a tree or a crag | no |
| `#:<prop>` | An obstacle, and the top-left tile of the prop `<prop>` in `Props.csv`, drawn as one sprite over its whole footprint ([props](#props)) | no |
| `~` | Water | no |
| `T` | The merchant, written as one block of 2 × 2 `T` tiles; it is used from a tile beside any of them | no |

No code starts with `=`, `+`, `-` or `@`, which a spreadsheet program takes as the start of a formula. Setting
the tile columns narrow and giving each code a fill colour with a conditional-format rule (for allotments, one
on "begins with `A:`") makes a 100 × 60 map comfortable to edit.

**Layouts can differ in size.** The header has a `Rows[].Tiles[N]` column for every column of the widest layout, and a
narrower layout's rows end at its own width: either with no cells past it, as the sheet is committed, or with
empty cells there, as a spreadsheet program saves it. Both build the same.

**Allotments are drawn, not listed.** Every tile of an allotment is written `A:<label>`, and all the tiles with
the same label are one allotment, so an allotment is exactly where its soil is, and there is no second list to
keep in step with the map. The label is the allotment's id, which ownership is recorded by, so it doesn't
depend on where the allotment is or on the order allotments come in; a new layout that carries an allotment
over keeps its label. An allotment can be any set of tiles: it need not be a rectangle, in one piece or of any
given size, and allotments may touch, since their labels tell them apart. `Meadow` labels its allotments with
numbers, `A:1` to `A:30`; `Lakeside` by the side of the lake they lie on (`A:n1` to `A:n7`, `A:e1` to `A:e8`,
...); `Hollow` by glade (`A:w1` to `A:w10`, `A:m1` to `A:m10`, `A:e1` to `A:e10`).

A label may have letters, digits, `_`, `-` and `.` (the characters the SDK's config parser accepts in a
`StringId`, except that a label may also start with a digit). A bare `A`, an `A:` with no
label, or a label with any other character (a space, say) fails the build, naming the cell. Labels are
case-sensitive: `north` and `North` are two different allotments.

**A layout never loses an allotment, and a layout in use is never removed.** Worlds record who owns what by
label, so once a world uses a layout, keep that layout in the sheet under the same id, and never remove or relabel
any of its allotments. The build can't check this, since it sees only one version of the config at a time, and the
game assumes it rather than handling it: a world whose layout is missing from the published config refuses to start
(its error is in the server log) until a config with the layout is published again, and a removed allotment is not
noticed at all.

**Every sheet row down to the next layout's id is a map row**, so a blank row inside a layout, or between
two layouts, is a blank map row and fails the build rather than being skipped.

### The layouts

Three, each with a character of its own and 30 allotments. The same count on every layout is deliberate: the
world list is ordered by vacant allotments, so with different counts every world of the smaller layout would
sort below every world of the larger one, however new, and the list is cut off at `GameTimings:WorldListSize` worlds.

| Layout | Size | The place |
|---|---|---|
| `Meadow` | 100 × 60 | An open meadow: five rows of six 10 × 5 allotments (`A:1` to `A:30`), a path along the south with a wider one down to the merchant, two ponds in the south, big trees and boulders here and there. The spawn point is across the path from the merchant. |
| `Lakeside` | 90 × 56 | A lake in the middle with an uneven shore, the merchant on its south shore, and a path ringing the lake. The 30 allotments, 8 × 5 each, lie around the lake: seven to the north and seven to the south, and two columns of four on each side, labelled by their side (`n1`–`n7`, `s1`–`s7`, `w1`–`w8`, `e1`–`e8`). Big trees stand in the corners and by the lake. The spawn point is south of the merchant, on a short path to the southern allotments. |
| `Hollow` | 120 × 36 | A long, narrow valley between ragged mountainsides, wooded with big trees along both edges, with a winding path down its length. The allotments are small, 5 × 4, in three glades of ten (`w1`–`w10`, `m1`–`m10`, `e1`–`e10`), five above the path and five below in each. The merchant stands by the path in the middle glade, with the spawn point beside it, and a pond lies in the east glade, which the path skirts. |

`Meadow` was drawn by hand in a spreadsheet; `Lakeside` and `Hollow` were drawn with a one-off script, and the
sheet is what is kept and edited. Every layout's treasure marks come from `tools/mark-treasure-tiles.py`
([buried treasure](#buried-treasure)). A new world gets one of them at random unless the operator creating it
chooses one, and the development map preview draws any of them (`/dev/map?layout=<id>`, see
[`docs/client.md`](../docs/client.md#development-and-test-url-parameters)).

**The build refuses a layout** that has rows of different widths, a blank row, an empty cell, an unknown code or a bad
allotment label, a side longer than `MapLayoutParser.MaxMapSide`, other than exactly one spawn point, a merchant that isn't
exactly one block of 2 × 2 `T` tiles (none, a block of another shape, or a `T` outside the block, each named by its cell), no
allotments, or any allotment tile or the merchant that can't be walked to from the spawn point (in steps to the four
neighbouring tiles; for the merchant, to any tile next to it). Every tile of every allotment is checked, not one per
allotment, so a piece of an allotment walled off from the rest is caught. It also refuses a `MaxPlayersPerWorld` in
`Global.csv` below any layout's allotment count, because room for every owner is held within that limit.

### Props

A **prop** is what players see of an obstacle, such as a boulder or a 2 × 2 big tree, drawn as one sprite over its whole
footprint. It is only how the map looks: every tile under it is an obstacle (`#`) and blocks movement as any obstacle does. The
top-left tile of its footprint is written `#:<prop>`, and every other tile it covers `#`, so a boulder is `#:boulder` and a big
tree is

```
#:big-tree,#
#,#
```

`Props.csv` has one row per prop:

| Column | Holds |
|---|---|
| `Id #key` | What a `#:<prop>` tile writes. An allotment label's characters. |
| `Art` | The prop's sprite in the clearing art pack: `big-tree` is the pack's `prop.big-tree`. Lower-case letters, digits and dashes. A unit test checks that the pack has every one, with the same footprint. Art the pack doesn't have is drawn tile by tile, as plain rocks. |
| `Width`, `Height` | Its footprint, in tiles across and down. |
| `Hint` | Optional: the treasure hint label (in `TreasureHints.csv`) of the grass next to it, such as `rock` ("next to a rock") for a boulder and `tree` ("by a big tree") for a big tree; empty marks nothing. Only `tools/mark-treasure-tiles.py` and the bots read it ([buried treasure](#buried-treasure)). |

**The build refuses** a `#:` tile with no prop or a bad id, a prop `Props.csv` doesn't have, a footprint that runs off the
map, a tile under one that isn't an obstacle (`#`), and two that overlap, each naming the cell that writes the prop; and a prop with no
`Art`, a footprint side out of range, or a `Hint` that isn't a label.

## Buried treasure

**Where a treasure can be.** A layout marks the tiles a treasure can be buried on as `D:<label>`: grass, drawn like any
other, whose label names what it is near. The label has an allotment label's characters and must be a `Label` in
`TreasureHints.csv`, whose `Text` players read in the hint ("They say there's a treasure buried *next to a rock* in the
north-west part of the clearing…"). The config build doesn't check that a tile is near what its label says; the script
below (with `--check`) and a unit test do. A layout with no `D:` tiles never gets treasure. **The marks are server-only:** the config clients get has none, so to a client a `D:` tile is plain
grass and it can't list where a treasure could be. Every layout's marks are made by a script, not by hand: every plain grass tile next to water in any of the
8 directions is `D:pond` ("by the water": a pond, or the lake), and every other one next to a prop with a `Hint` is marked with
that hint (`D:rock` next to a boulder, `D:tree` next to a big tree): water first, then a prop. After changing the props or the
water of any layout, or adding one, run it again and rebuild:

```bash
python tools/mark-treasure-tiles.py                    # re-marks every layout in MapLayouts.csv
python tools/mark-treasure-tiles.py --layout Lakeside  # re-marks one layout
python tools/mark-treasure-tiles.py --check            # exit 1 if any layout isn't marked as the rule says
```

**What a treasure holds** is `TreasureContents.csv`: every entry, each in an amount drawn from `Min` to `Max` (both
included) when the treasure is buried: some coins and a few seeds. It is
`[ServerOnly]`: the config a server sends clients, and the web client's built-in copy, have no entries, so a client
can't read what the next treasure holds. **The shovel** is the item type that `Global.csv`'s `ShovelItem` names, which
the merchant sells and the starter kit doesn't give.

**The build refuses** a `D:` tile with a bad label or one `TreasureHints.csv` doesn't have, a `D:` tile that can't be
walked to from the spawn point, a hint with no text or too long a text, contents with no entries, an unknown or repeated
item, an amount out of range, a `Min` above its `Max`, and timings out of range.

## How a sheet is written

- **The header row names members.** A column header is the member name, exactly and case-sensitively;
  `displayname` does not match `DisplayName`. An unknown header fails the build — *unless every cell under it
  is empty*, in which case the column is silently dropped, so a typo'd column nobody has filled in yet will
  pass. (A type may instead take its columns from a constructor tagged
  `[MetaGameConfigBuildConstructor]`, matching parameter names case-insensitively. The game's types don't.)
- **One column carries the key**, tagged `#key`. A single-object entry such as `Global.csv` is the
  exception: it is written as `Member,Value` rows instead.
- **A blank cell means "not written here"**, which leaves the member at its C# default.
- **A multi-row item** leaves the key cell empty on its continuation rows, and ends at the next row that
  fills one — the key cell alone decides the grouping. A collection member is written as a `Foo[]` column,
  one element per cell down the item's rows (or across the `Value` span in a `Member,Value` sheet); `Foo[N]`
  addresses one element, and a dotted header (`Schedule.Start.Date`) reaches a nested member. A `Foo[]`
  column does not by itself make an item multi-row.
- **`//` in a header cell drops the column; `//` in the leftmost cell drops the row.** That is where a note
  to the next editor goes. The test is the raw cell value, untrimmed, so the `//` must be the first two characters.

`Global.csv` exercises only the first three of these. `MapLayouts.csv` is a multi-row item whose rows are the
elements of a collection, each with a horizontal collection of its own, and `WorldNames.csv` writes its two
collections across the `Value` span.

## Rules worth keeping

- **An id that saved state stores is permanent**: an item type's, a clothing slot's, a layout's, and an allotment's label.
  Such a row can be repriced or renamed, but not re-keyed.

## The over-the-air demo

Any `Global.csv` value is the shortest demonstration in the repo: change it, build, publish the archive from the LiveOps
Dashboard on a running server, and the next session sees the new value — no client build, no server restart. Read the
result back from the archive the server hands out rather than from the file it was built from, which is what `--print`
is for.

The build tool does not publish. Making an archive active is a Dashboard action, which owns the
authentication and the audit trail for a change that takes effect immediately for every session that
follows.

## The E2E overrides

`E2EOverrides/` holds what the E2E harness (`run_e2e.py`, with `e2e.toml`) changes in these sheets for its own stack, so that the
tests don't wait out what a player waits for: a carrot that ripens in seconds, a shorter pause before Confirm after a trade
changes. Each file is named after the sheet it changes and holds that sheet's key column (`Member` in `Global.csv`,
`Seed #key` in `Crops.csv`) and only the columns it changes, one row per key:

```csv
Seed #key,GrowTime
carrot-seeds,9s
```

Every other sheet, row and cell is the one here. A sheet, column or row these sheets don't have is refused rather than
ignored, so renaming a member can't leave the tests silently waiting out the real value. The build is otherwise the same,
validation included. The committed archives, and so offline mode and every deployed server, have only these sheets.
