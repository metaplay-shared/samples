# Hidden information

Every client in a world runs the world's actions on its own copy of the world's model, as the Metaplay SDK's multiplayer
entities do, and the SDK compares checksums of the copies to catch any that drift apart. But, by design, a player does not
see another player's belongings. The sample keeps the belongings that a world has in custody ([`custody.md`](custody.md))
out of the shared parts of the `WorldModel`, gives each client a private copy of its own player's belongings only, and
writes every world action so that it runs correctly on a copy that has the sender's belongings and on one that doesn't.
What only the server can decide, such as whether a trade succeeds or a dig finds the treasure, the server decides as the
action reaches it, and augments the action for clients to see. This doc is about how the copies stay in agreement on
everything they share while each holds a different part of the hidden state.

## What is hidden and what is shared

| State | Server's copy | The client's copy |
| --- | --- | --- |
| A player's belongings in custody (`WorldModel.Custody.ByPlayer`) | Everyone's | Only for the client's own player |
| The custody token numbering (`WorldCustody.Epoch`, `NextSeq`) | Yes | No |
| Check-outs waiting for an answer (`WorldModel.CheckOuts`) | Yes | No |
| The treasure's tile and contents (`WorldModel.TreasureSecrets`, [`treasure.md`](treasure.md)) | Yes | No |
| Characters, their positions and visible outfits | Yes | Yes |
| Allotment owners, crops, ground items, the merchant's stock, the chat | Yes | Yes |
| Trades in progress, including each side's goods | Yes | Yes |

A character's outfit is visible by design, so the world keeps it twice: in the owner's belongings in custody, and as a copy
on the character (`WorldCharacter.Outfit`) that the clothing actions change together with it
([`inventory-and-outfit.md`](inventory-and-outfit.md)).

Trades are in the shared model, so every client in the world has them, though only the two traders' clients show them
([`Trade.cs`](../SharedCode/Trading/Trade.cs)). A modified client could read the goods offered in someone else's trade. The
sample accepts that to keep the sample simple; a real game that wanted offers private would keep them out of the shared model
the same way as the belongings in custody.

## How the model splits it

**Server-only members.** `WorldModel.Custody`, `CheckOuts`, `TreasureSecrets` and `IsServerCopy` are `[ServerOnly]`
([`WorldModel.cs`](../SharedCode/World/WorldModel.cs)). The SDK saves them with the model, but leaves them out when it sends
the model to a client and when it computes a checksum. So a client's copy starts with no belongings in custody at all. On a
game config member, `[ServerOnly]` means that the config clients get leaves the member out, so a client's copy holds its
default instead ([`content-and-config-updates.md`](content-and-config-updates.md#server-only-content)).

**The owner's private copy.** As a client's session subscribes to the world, the SDK asks the model for that member's private
state (`WorldModel.GetMemberPrivateState`), and the world answers with a copy of the member's own belongings in custody
([`CustodyModel.cs`](../SharedCode/Custody/CustodyModel.cs)), which the client applies to its copy.

**Changes only the owner sees.** When the world accepts a check-in, its actor sends the owner's client its belongings with a
per-member action, `WorldSetOwnBelongingsInCustody`, before the character arrives. That is how a client whose session
subscribed before the check-in gets them. A per-member action (the SDK's `ExecuteActionPerMember`) reaches only the named
member's client, and doesn't run on the server's copy, which the actor has already changed.

**Changes by ordinary actions.** From then on, the owner's copy follows the server's by running the same world actions as
everyone else. That only works if every action gets the server's result on each copy, which is what the rest of this doc is
about.

**The server's copy.** The world's actor marks its own copy with `IsServerCopy`. Actions read it only to decide whether to
touch other server-only state, such as queuing a check-out, and never to decide anything visible, so the copies still agree.

| Copy | Has the sender's belongings in custody | Has `IsServerCopy` |
| --- | --- | --- |
| The server's | Yes | Yes |
| The sender's client | Yes | No |
| Another player's client | No | No |

## Writing a world action

Each world action that a player sends is derived from the `WorldClientAction` base class
([`WorldActions.cs`](../SharedCode/World/WorldActions.cs)). The server runs it first, and then every client runs it as the
server sent it, the sender's included. The base class refuses it on every copy alike if the sender's character isn't in the
world.

An action checks and changes the belongings in custody only where the copy has them, and decides the visible part from the
model and the action alone. `WorldDropItems` ([`WorldItemActions.cs`](../SharedCode/World/WorldItemActions.cs)) is the
pattern:

```csharp
// The custody is null only on another player's client, which can't see the dropper's belongings.
// That client runs only drops that the server has allowed, so it skips this check.
BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
if (custody != null && !custody.Belongings.Inventory.Has(Type, Count))
    return ActionResults.NotEnoughItems;

// ... visible checks, from the model and the action only ...

if (commit)
{
    // On another player's client, the custody is null, and only the visible part changes: the stack on the ground.
    if (custody != null)
        custody.Belongings.Inventory.Remove(Type, Count);
    landed = model.AddGroundItem(Type, Count, tile, PlayerId, now);
}
```

Another player's copy can skip the check because it runs only actions that the server accepted, on which the check passed.
The SDK sends an action the server refused back only to its sender, whose copy has the belongings and refuses it the same
way, and gives every other client a no-op in its place.

Every world action that reads or changes belongings in custody follows the pattern, and these rules:

- **A visible check never reads the belongings in custody.** If whether a stack lands on the ground depended on the dropper's
  inventory, another client couldn't work it out, and its ground would differ from the server's.
- **A visible change never depends on the belongings in custody either.** What the action puts in the shared model has to
  come from the shared model and the action's own members.
- **An action changes only the sender's belongings in custody**, except in a step the server decides
  ([below](#what-only-the-server-can-decide)). Another player's belongings aren't on the sender's copy.
- **An action that changes belongings in custody implements `IBelongingsInCustodyAction`**, which names whose belongings it
  may have changed, for the debug check ([below](#the-debug-check-of-the-owners-copy)).

## What only the server can decide

Some outcomes depend on hidden state that the sender's copy doesn't have. The server decides those in the action's
`AugmentOnServer`, which runs on the server just before the action executes. It fills in the members of the action that the
server decides, overwriting whatever a client put in them, and every copy then reads the outcome from the action.

- **A trade's resolution** (`WorldConfirmTrade`, [`TradeActions.cs`](../SharedCode/Trading/TradeActions.cs),
  [`trading.md`](trading.md)). Whether the goods change hands depends on whether both traders still hold what they offered,
  and only the server sees both inventories. When the goods move, each trader's client changes only its own belongings in
  custody, and every other client only sees the trade end.
- **A dig's find** (`WorldDig`, [`TreasureActions.cs`](../SharedCode/Treasure/TreasureActions.cs), [`treasure.md`](treasure.md)).
  Only the server knows the treasure's tile, so it decides what the dig turns up, and only for a dig that passes the checks,
  so a refused dig reveals nothing.

`AugmentOnServer` also does work that every copy could do but that is better done once on the server: a move's route
(`WorldMoveCharacter`, [`presence-and-movement.md`](presence-and-movement.md)).

The other direction, a server action that must tell the server's copy something that clients must not learn, uses
`[ServerOnly]` members of the action itself. The SDK leaves them out of the action it sends, so `WorldBuryTreasure` tells
clients only the hint's label and region, and only the server's copy records the treasure's `Tile` and `Contents`.

## How the checksums still agree

The server's copy, the owner's and every other client's agree on everything checksummed, as long as each action follows
the rules above. A visible change computed from hidden state would show up as an ordinary checksum mismatch.

The owner's private copy is a different matter: no SDK checksum covers it, so nothing would notice if it came to differ from
the server's.

### The debug check of the owner's copy

Where the environment has development features enabled, the world checks the owners' copies itself
([`WorldActor.Custody.cs`](../Backend/Server/World/WorldActor.Custody.cs)):

1. After each successful action that implements `IBelongingsInCustodyAction` ([`CustodyActions.cs`](../SharedCode/Custody/CustodyActions.cs)),
   the world's actor notes the players whose belongings it may have changed (`GetOwnersOfBelongingsInCustody`): the sender,
   and for a trade's resolution the other trader too.
2. It sends each of them a per-member `WorldCheckOwnBelongingsInCustody` with the checksum of the server's copy of their
   belongings in custody.
3. The owner's client compares it with the checksum of its own copy, and on a difference its client listener hears
   `OnCustodyDrift`.

A drift is a bug. The web client then ends its session as the SDK ends one whose copy of the world is out of sync
([`WorldClient.Listeners.cs`](../WebClient/Services/WorldClient.Listeners.cs)), and a bot logs an error and ends its
session. A new world action that changes belongings in custody must implement `IBelongingsInCustodyAction`, or this
check never looks at it.

## Adapting it

- **Put a secret in a `[ServerOnly]` member**, and send each player their own part as member private state and per-member
  actions.
- **Write each action for all three copies**: the check on hidden state only where the state is there, and the visible part
  from the shared model and the action alone.
- **Let the server decide what depends on a secret it doesn't share**, in `AugmentOnServer`, and carry the outcome in the action.
- **Check what the SDK can't.** A private copy that no checksum covers needs a check of its own, like the debug check above.

## Tests

The shared-code unit tests run each world action on three copies and compare them, with helpers in
[`TestModels.cs`](../Backend/SharedCode.Tests/TestModels.cs):

| Helper | What it gives |
| --- | --- |
| `ClientCopyOf(world)` | Another player's copy: the world sent over the network, without its server-only state |
| `OwnerCopyOf(world, player)` | The owner's copy: another player's copy plus that player's private state, applied as the client applies it |
| `ExecuteFrom(world, issuer, action)` | Runs a client action on the server's copy as the actor does: `ValidateOnServer`, then the action |
| `AsSent(action)` | The action as the server sends it, without its server-only members |
| `Checksummed(world)` | The world as the checksums see it |

A typical test runs the action on the server's copy with `ExecuteFrom`, then runs `AsSent` of it on the owner's copy and on
another client's copy, and asserts that the owner's belongings in custody match the server's, that the other copy has none,
and that all three `Checksummed` results are equal. Examples:

- `APickUp_OnTheServer_TheOwnersCopy_AndAnotherClients_Agrees_AndFillsTheOwnersInventoryOnly` in `CustodyTests`, and the
  tests of the same form in `AllotmentTests`, `AppearanceTests`, `FarmingTests`, `MerchantTests` and `MerchantStockTests`.
- `TheResolution_OnTheServer_BothTradersCopies_AndAnotherClients_Agrees` and `AFailedTrade_IsCarriedToEveryCopy_ByTheServersAnswer`
  in `TradeTests`.
- `AFind_OnTheServer_TheFindersCopy_AndAnotherClients_Agrees` and `AClientsCopyOfTheWorld_NeverHoldsTheTreasuresTileOrContents`
  in `TreasureTests`.
- Refusals: `ADropOfMoreThanIsHeld_IsRefused_ByTheServerAndTheOwnersCopyAlike`, and the `ARefused…_GoesBackToItsSender…`
  tests, which run a refused action on the sender's copy and check that it is refused the same way.
- The split itself, in `CustodyTests`: `TheOwnersClient_GetsItsOwnBelongingsInCustody_AndNoOtherClientGetsAny`,
  `TheWorldsServerOnlyState_IsNotSentToClients`, `TheWorldsTokenNumbering_IsServerOnly_AndMakingATokenChangesNoChecksum`,
  and the checksum tests (`TheChecksum_IsTheSameOnTheServerAndOnTheOwnersCopy`, `TheChecksum_OfFixedBelongingsInCustody_IsAFixedNumber`,
  `TheChecksum_ChangesWithAnyChange`).

End to end, the debug check runs on the harness's stack, where development features are on, and a browser test fails if
one of its pages found a drift.

## See also

- [`custody.md`](custody.md): how the belongings get into the world's custody and back.
- [`trading.md`](trading.md) and [`treasure.md`](treasure.md): the two features that need the server's decision.
- [`testing.md`](testing.md): the test layers and the E2E harness.
