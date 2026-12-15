# Trading

Two players standing next to each other in a world can swap items, coins among them. A trade is all-or-nothing: either both
sides' goods change hands or nothing does. What makes this simple is custody ([`custody.md`](custody.md)): while players are in
a world, the world holds both of their inventories, so the exchange is one world action on one entity's state, with no
messages between two player entities, no escrow and no rollback. The difficult part is that each player's inventory is
secret from every other client, so no client can tell whether the trade will go through. The server decides that as the
final confirmation reaches it, puts the decision in the action, and every copy of the world applies the same outcome.

## The pieces

| Where | What |
| --- | --- |
| [`Trade.cs`](../SharedCode/Trading/Trade.cs) | The state: `Trade`, its two `TradeSide`s, `TradePhase`, `TradeEndReason`, and `WorldTrades`, the world's trades and proposal cooldowns (`WorldModel.Trades`). |
| [`TradeActions.cs`](../SharedCode/Trading/TradeActions.cs) | The five world client actions a trader sends. |
| [`TradeRules.cs`](../SharedCode/Trading/TradeRules.cs) | Who may propose, the server's decision, completing and ending a trade, the tick that ends trades out of reach, and the refusal codes (`TradeResults`). |
| [`ItemBundle.cs`](../SharedCode/Items/ItemBundle.cs) | A side's goods: an immutable set of item types and counts, and `IsValidAsTradeGoods`. |
| [`TradePanel.razor`](../WebClient/Components/Trading/TradePanel.razor) | The web client's trade button, prompts and trade sheet. |

## A trade, step by step

Each step is a world client action ([`worlds.md`](worlds.md#world-actions)): the client sends it, the world checks it and runs
it, and every client in the world runs it too.

| Action | Sent by | What it does |
| --- | --- | --- |
| `WorldProposeTrade(partner)` | The proposer | Creates a trade in the `Proposed` phase, with a new id. |
| `WorldRespondToTrade(id, accept)` | The partner | Accepting moves the trade to `Negotiating`, at revision 1. Declining ends it. |
| `WorldSetTradeGoods(id, goods)` | Either trader | Replaces all of the sender's goods, and makes a new revision. |
| `WorldConfirmTrade(id, revision)` | Either trader | Confirms the trade as it stood at that revision. The second side's confirmation resolves it. |
| `WorldCancelTrade(id)` | Either trader | Ends the trade. |

**Proposing.** `TradeRules.CheckProposal` allows a proposal between two players within trading reach of each other, when
neither is away or already in a trade and the proposer isn't on a cooldown for this partner. A proposal that waits for its
answer counts as a trade. Trading reach is the same tile or one next to it (`PositionRules.IsWithinTradingReach`,
[`PositionRules.cs`](../SharedCode/World/PositionRules.cs)), judged at the world's time, since characters move.

**Goods.** A side's goods are an `ItemBundle` of at most `TradeGoodsMaxItemTypes` item types (`IsValidAsTradeGoods`). Where
the copy running `WorldSetTradeGoods` can see the sender's inventory, it refuses goods the inventory doesn't have.

**The goods aren't set aside.** They stay in the inventory while the two negotiate, so the resolution checks them again.

**Revisions.** `Trade.Revision` is 1 when the partner accepts, and goes up by one with every change of goods. A side's
confirmation counts only while the revision it confirmed is still the trade's (`Trade.HasConfirmed`), so any change to either
side's goods takes back both confirmations, without a step of its own. `WorldConfirmTrade` carries the revision that the
sender's client showed, and the world refuses it if the trade has moved on. **A confirmation is always for exactly the goods
the player saw**, even when the other player changes their goods at the same moment.

**The confirm pause.** After each change, the web client keeps Confirm disabled for `TradeConfirmDelay`, so that a tap meant
for the old goods doesn't land on the new ones. The pause is the client's alone: the server doesn't enforce it, because the
revision rule is what makes a confirmation safe.

## The resolution: one action, decided on the server

When the second side confirms, that one `WorldConfirmTrade` resolves the trade. Whether it completes depends on both
traders' inventories, which only the server can see, so the server decides it as the action reaches it:

1. `WorldConfirmTrade.AugmentOnServer` runs on the server just before the action. If the action would succeed and the other
   side has confirmed the same revision, it calls `TradeRules.DecideResolution`.
2. `DecideResolution` checks that each trader's inventory in custody still holds all of their goods, and has room for the
   other side's once their own have left. The first side that fails is the one the trade fails for.
3. The server writes the outcome into the action's server-filled members, `Completes`, `FailedBy` and `OtherId` (the other
   trader), and the action goes to every client with them.
4. Every copy runs the action. If `Completes` is set, `TradeRules.Complete` moves the goods; otherwise the trade ends as
   `Failed`. Either way the trade leaves the world in the same action.

`Complete` changes each inventory only where the copy can see it: the server's copy moves both sides' goods, each trader's
own client only its own, and another player's client none, so it only sees the trade end. The copies still agree on
everything they hold.

`WorldConfirmTrade` names both traders as owners of the belongings it changes (`IBelongingsInCustodyAction`), so where the
debug check of belongings in custody is on, it checks both traders' private copies after a resolution
([`hidden-information.md`](hidden-information.md#the-debug-check-of-the-owners-copy)).

**Why this is atomic.** Both inventories are part of the world's state while the traders are in it, and a world action runs
whole or not at all. There is no moment when one side has given and the other hasn't received. A failed trade costs nothing:
nothing moved, and both players are told. A game that kept inventories in each player's own entity would need a protocol
between the two entities instead, with a way to undo a half-finished exchange.

## What each client sees

Two kinds of state meet in a trade, and they are handled differently ([`hidden-information.md`](hidden-information.md)):

- **The trade is shared.** `WorldModel.Trades` is in the shared model, so every client in the world has every trade, both
  sides' goods included, though the web client shows a trade only to its two traders. That keeps the sample simple; a game
  that needs private trades would keep the goods out of the shared model.
- **The inventories are secret.** Each client sees only its own player's belongings in custody, so the checks that need an
  inventory, of the goods and of the whole resolution, run only where it is visible. Another client runs a trade action only
  after the server has accepted it, so it can skip what it can't check.

A refused trade action goes back only to its sender, whose client hears it through `IWorldModelClientListener.OnTradeActionRefused`
([`WorldModelListeners.cs`](../SharedCode/World/WorldModelListeners.cs)). `OnTradeEnded` is heard on every client, and the web
client's `WorldClient` passes it on only for a trade its player is in
([`WorldClient.Listeners.cs`](../WebClient/Services/WorldClient.Listeners.cs)).

## What ends a trade

`TradeRules.End` removes the trade from the world and reports why (`TradeEndReason`) to the clients:

| Reason | When |
| --- | --- |
| `Completed` | The resolution moved the goods. |
| `Failed` | The resolution found a side without all of its goods, or without room for the other's. |
| `Declined` | The partner declined the proposal, or cancelled it. |
| `Cancelled` | A trader cancelled the trade. |
| `WalkedAway` | At a tick, the two were out of trading reach. |
| `Left` | A trader left the world (`WorldPlayerLeft`). |
| `Disconnected` | A trader went away: their connection was lost or their app paused (`WorldPlayerAway`). |

**Walking away** is checked on the world's tick (`TradeRules.OnTick`), because where a character is depends on the world's
time. The trader to blame is the one who is walking, so that the web client can say who walked away.

**Leaving and going away** end the trade in the same action that removes the character or marks it away
([`WorldActions.cs`](../SharedCode/World/WorldActions.cs)). So both traders of a trade are always in the world and not away.

**The proposal cooldown.** When a proposal is declined or a trade is cancelled, by either trader, the proposer can't propose
to the same partner again for `TradeProposalCooldown` (`WorldTrades.Cooldowns`), so that a "no" can't be met with the same
prompt over and over.

**Trades aren't saved.** `WorldTrades.ById` is `[Transient]`: a world restored from the database has nobody in it, so it
can have no trades. The next id (`NextId`) is saved, so a restored world never reuses a trade id, and so are the
cooldowns.

## Config

In [`Global.csv`](../GameConfigSource/Global.csv) ([`GlobalConfig.cs`](../SharedCode/GameConfigs/GlobalConfig.cs)), checked
at build in [`SharedGameConfig.Validation.cs`](../SharedCode/GameConfigs/SharedGameConfig.Validation.cs):

| Member | Meaning |
| --- | --- |
| `TradeConfirmDelay` | How long the client keeps Confirm disabled after a change. 0 turns the pause off. |
| `TradeProposalCooldown` | How long a proposer waits after a "no". 0 turns the cooldown off. |
| `TradeGoodsMaxItemTypes` | The most item types one side's goods can hold. |

The end-to-end tests shorten the confirm pause through an override sheet ([`testing.md`](testing.md#short-timings)).

## The web client

[`TradePanel.razor`](../WebClient/Components/Trading/TradePanel.razor) is the whole trading UI:

- **Above the bottom bar**, a "Trade with ..." button appears when another player is within trading reach, not away and not
  trading. Once proposed, it says the client is waiting for the answer, with Cancel. The partner sees the proposal with
  Decline and Accept.
- **The trade sheet** shows two columns, what the player gives and what the other player gives, each with that side's status.
  "Add items" opens a picker over the player's inventory in custody.
- **Confirm** is enabled only while the player could confirm the trade as it stands, still holding all of their goods, and the
  confirm pause is over. A note tells the player when the other side changed their goods.
- **When the trade ends**, a note says why. A refused action gets a note of its own, such as "Give them a moment before asking
  again" for a proposal during the cooldown.

## Adapting it

- **Anything a world holds in custody can be traded the same way.** A new kind of goods needs a place in `TradeSide`, a
  check in `DecideResolution`, and a move in `Complete`, each applied only where the copy can see the belongings.
- **Keep the decision in `AugmentOnServer`.** A rule that needs both inventories can run only on the server. A rule that needs
  only the shared model, such as reach or phases, runs on every copy.
- **Keep the revision check.** It is what lets both sides change their goods freely without one confirming goods they
  didn't see.

## Tests

- [`TradeTests.cs`](../Backend/SharedCode.Tests/TradeTests.cs) (shared-code unit tests) covers proposals and their
  checks, revisions and confirmations, walking out of reach, the cooldown, and a restored world with no trades and fresh
  ids. Its tests of the resolution run the actions on the server's copy, both traders' copies and another player's, and
  compare them, a failed trade carried to every copy by the server's answer included
  (`AFailedTrade_IsCarriedToEveryCopy_ByTheServersAnswer`).
- [`TradingTests.cs`](../WebClient.Tests/TradingTests.cs) (browser tests) has two players trade items and coins, change goods
  after the other confirmed, walk away, fail a trade whose items are gone, and decline a proposal.
- The bots trade with each other and accept players' proposals ([`bots.md`](bots.md#trading)).

## See also

- [`custody.md`](custody.md): why the world holds both inventories.
- [`hidden-information.md`](hidden-information.md): what each client can see of the world, and how shared actions handle it.
- [`inventory-and-outfit.md`](inventory-and-outfit.md): the inventory the goods come from.
- [`presence-and-movement.md`](presence-and-movement.md): where characters are, and being away.
- [`bots.md`](bots.md): bots that trade.
