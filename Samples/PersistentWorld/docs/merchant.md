# The merchant

The merchant is a shop that stands at a fixed place in every world. Players sell it what they carry for coins, buy seeds, a
shovel and clothes from it, buy second-hand what other players sold it, and claim a small handout of coins when they have run
out. It is the economy's steady source of coins, and the reason a harvest is worth something. The merchant's state is simply
a part of the world's model. Every order is one world action that moves items and coins in the player's belongings in
custody ([`custody.md`](custody.md)), so an order is decided in one place, at one time, with no cross-entity messages.

Items and coins are in [`inventory-and-outfit.md`](inventory-and-outfit.md).

## The merchant on the map

Each map layout has one merchant, written as a 2 x 2 block of `T` tiles in the `MapLayouts` sheet (`MapLayoutInfo.Merchant`,
in [`MapLayout.cs`](../SharedCode/World/MapLayout.cs)). Its tiles are blocked, like an obstacle. A character is **near the
merchant** on any tile next to one of them (`PositionRules.IsNearMerchant`), and every order must be made from there. What the
config build requires of the merchant's tiles is in [`GameConfigSource/README.md`](../GameConfigSource/README.md#map-layouts).

The map draws the merchant with the art pack's `prop.merchant` ([`world-map.js`](../WebClient/wwwroot/js/world-map.js)).
Tapping it walks the character to a walkable tile beside it (`MapLayoutInfo.TryGetTileBesideMerchant`).

## Prices

Each item type has up to three prices in the `MerchantPrices` sheet, named from the player's point of view
([`MerchantPrices.cs`](../SharedCode/Merchant/MerchantPrices.cs)): `BuyPrice` for what the merchant **always sells**, without
limit; `SellPrice` for what it **buys**; and `SecondHandPrice` for what it stocks from what players sold it, which others then
**buy second-hand**. How the sheet is written, and the rules the config build holds the prices to (`MerchantPricesValidation`),
are in [`GameConfigSource/README.md`](../GameConfigSource/README.md#the-merchants-prices). The rules keep the economy from
leaking: nothing can be bought and sold back for a profit, a player is never stuck with an item the merchant won't take, and
the handout always buys a seed ([below](#the-handout)).

That a round of farming pays (every harvest sells for more than its seed costs) is a property of the shipped numbers, not a
build rule; a config build test checks it (`TheShippedMerchantPrices_MakeEveryCropPay_AndTheHandoutBuysASeed` in
`tools/GameConfigGen.Tests/`).

## Orders

Each kind of order is one world action, carrying only the item type and the count
([`MerchantActions.cs`](../SharedCode/Merchant/MerchantActions.cs)). The world works out the coins from its own config, so the
client can't name a price. The rules are in `MerchantRules` ([`Merchant.cs`](../SharedCode/Merchant/Merchant.cs)):

| Action | What it does, in one step |
| --- | --- |
| `WorldSellToMerchant` | The items leave the inventory, the coins join it, and the items go into the stock if they have a second-hand price. |
| `WorldBuyFromMerchant` | The coins leave the inventory and the items join it. |
| `WorldBuySecondHandFromMerchant` | As a purchase, and the items leave the stock. |

The world refuses an order for an item that the merchant doesn't trade that way, one that the player can't pay for, supply or
hold, and a second-hand one beyond the stock.

**The position is checked last.** The world judges it at its own time, which runs a little ahead of the time the client draws
the world at ([`client.md`](client.md)). So the client runs the same rules on its copy to decide what to offer,
ignoring only `NotNearMerchant`, and leaves the position to the world.

**Other players' clients see only what is visible.** The inventory checks and changes need the belongings in custody, which
only the server and the sender's own client have ([`hidden-information.md`](hidden-information.md)). Another player's client
skips them and changes only the stock: a purchase of what the merchant always sells changes nothing it can see.

## The second-hand stock

`WorldModel.MerchantStock` is a count per item type of what players sold the merchant that no player has bought from it
([`MerchantStock.cs`](../SharedCode/Merchant/MerchantStock.cs)). Each world has its own: what is sold in one world is
for sale only there. It is saved, sent to every client in the world and checksummed, so every player there sees the same
stock, and only `WorldSellToMerchant` and `WorldBuySecondHandFromMerchant` change it, each deciding the change from the
action and the visible model alone.

A sale adds to the stock up to `MerchantStockMax` of each item type. The merchant pays for the whole sale, and what doesn't
fit isn't stocked, which keeps one world's stock bounded however much its players sell. Orders run one at a time on the
world's timeline, so when two players buy the last of a stock, the first order to arrive gets it and the second is refused.

## The handout

A player who has run out of coins can claim a handout of `MerchantHandoutCoins` with `WorldClaimHandoutFromMerchant`, near the
merchant like an order. A player may claim it while holding at most `MerchantHandoutMaxCoins` coins, and once per
`MerchantHandoutCooldown`. Only the coins the player holds count, so a player can get round the limit by dropping
their coins before claiming. That is accepted: the wait between claims keeps what it gains small.

The time of the last claim is part of the player's belongings (`Belongings.HandoutClaimedAt`), so the wait is game-wide:
claiming in one world and then in another doesn't work. A new player's first claim is available at once. The config build
holds the handout values to the cheapest seed
([`GameConfigSource/README.md`](../GameConfigSource/README.md#the-merchants-prices)), so the handout always buys a seed, a
player who can still buy a seed can't claim it, and a claim always lifts the player out of being eligible.

## The merchant in the economy

Coins enter the game from several places: the starter kit, the merchant's purchases and handout, a buried treasure, which
can hold coins ([`treasure.md`](treasure.md)), an allotment's sale, which returns less than it cost ([`allotments.md`](allotments.md#selling)),
and mail from an operator. Trades only move coins between players ([`trading.md`](trading.md)). Coins leave the game through
allotment purchases, the merchant's sales, and stacks of coins that expire on open ground.

Of these, the merchant is the one a player can always turn to: produce becomes coins whenever they bring it, and the handout is
a floor under the economy, so no player can get stuck with no coins and no way to start farming again. The build's price rules
make sure the merchant itself can't be turned into a coin source by buying and selling back.

**Prices come from the world's config.** Every copy of a world runs on the world's config, and the merchant panel shows prices
and the handout from it too (the world model's `SharedConfig`), so what the player sees is what the world charges. The SDK's
player experiments don't reach worlds, which run on the baseline config, so a variant price in an experiment would never take
effect in an order. To keep the sample simple, the merchant's prices are the same in every world and fixed between config
updates; a real game might vary them by world or let supply move them.

## How the client shows it

[`MerchantPanel.razor`](../WebClient/Components/Merchant/MerchantPanel.razor) shows a "Talk to the merchant" pill while the
character stands near the merchant, which opens a sheet with four tabs:

- **Buy**: what the merchant always sells, with prices.
- **Sell**: what the player holds that the merchant buys.
- **Second-hand**: the world's stock, with how many are left.
- **Handout**: the claim button when the player may claim, and otherwise why not, with a marker on the tab while it can be
  claimed. Its wait is counted down at the world's model time.

The item tabs list items in groups by category, in the order of the `ItemCategories` sheet, with a quantity, the total and the
order button. An order shows as on its way until the world runs it, and a note over the map says whether it went through or
why it was refused, through the world client's listener (`OnSellToMerchant`, `OnBuyFromMerchant`,
`OnBuySecondHandFromMerchant`, `OnHandoutClaim`). For tests, `?merchantAnywhere=1` offers the pill wherever the player stands,
so that the world's refusal away from the merchant can be seen ([`client.md`](client.md#development-and-test-url-parameters)).

## Tests

- `MerchantTests` and `MerchantStockTests` (shared-code unit tests, `Backend/SharedCode.Tests/`).
- `MerchantTests` (browser tests, `WebClient.Tests/`).
- `GameConfigBuildTests.Merchant.cs` (config build tests, `tools/GameConfigGen.Tests/`).
- The bots visit the merchant to claim the handout, sell what they have spare and buy seeds and a shovel
  ([`bots.md`](bots.md#the-merchant)).

## See also

- [`inventory-and-outfit.md`](inventory-and-outfit.md): the items and coins that orders move.
- [`custody.md`](custody.md): why an order can change the player's belongings in one world action.
- [`crops.md`](crops.md): the farming that the prices pay for.
