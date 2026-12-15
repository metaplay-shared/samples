# Custody

In most games using Metaplay, the player's state resides in `PlayerModel`, the server-side player actor is always the authority on it, and client-issued `PlayerAction`s can freely operate on it according to the game's rules.

In this sample, the situation is more complex. Most of the player's state, called "belongings" (class `Belongings` in code), is transferred to a world entity when the player is in that world. We say the belongings are in that world's "custody". When the player is not in a world, the belongings are only in `PlayerModel`, not in any world's custody.

When the belongings are in a world's custody, the world is the authority on them. During this time, `PlayerModel` holds only a fresh, empty set of belongings, which collects whatever reaches the player meanwhile and joins the rest when they come home ([below](#what-reaches-home-during-a-visit)).

When a player enters a world, the belongings are "checked in" to that world; this begins the custody. When the player exits the world, they are "checked out" back to the player; this ends the custody. These two deliveries are where the hard cases are, such as crashes, lost answers and deliveries made twice, and most of this doc is about how each of them moves the belongings exactly once.

## Why custody

This custody system exists because while a player is in a world, almost everything that the player does is in the context of that world, and furthermore most of those operations also involve the player's own belongings. Having the belongings directly in the world makes it easy to safely operate on them.

For example, if the player drops an item, all that is needed is a world action that removes the item from the player's inventory (which is in the world's custody) and puts it on the ground. In contrast, without the custody system, the player's inventory would still be in `PlayerModel`, under the player entity's authority; doing the item drop operation safely would require a transaction mechanism between the player entity and the world entity, involving additional database operations to ensure no data is lost or duplicated if either entity crashes.

With the custody system, the check-in and check-out are the only transactions needed, and the rest can be ordinary world actions.

- **An in-world operation is one world action.** For example, a trade's completion moves the goods between two inventories in custody in the action
  that resolves the trade (`TradeRules.Complete`, [`trading.md`](trading.md)); a sale to the merchant takes the items and
  pays the coins in one action ([`merchant.md`](merchant.md)).
- **An operation needs no save of its own.** The world saves the belongings in custody with its own saves.
- **A crash can't put anything in two places.** The world's own state (the ground stacks, the crops, the merchant's stock)
  and the belongings in custody are in the same model and the same save. A world that crashes takes both back to that save
  together: a stack picked up just before the crash is back on the ground and out of the inventory, never in both.

The cost is that while a player is in a world, nothing outside it can change their belongings there. What reaches the
player meanwhile waits at home ([below](#what-reaches-home-during-a-visit)).

## The data

`Belongings` ([`Belongings.cs`](../SharedCode/Player/Belongings.cs)) is everything of the player's that an in-world feature
touches: the `Inventory` (coins included), the `Outfit`, the `Allotments` the player owns in every world (the player's side
of the ownership record, [`allotments.md`](allotments.md)), and `HandoutClaimedAt` and `LastDigAt`. What no in-world feature
touches, such as the player's name or mail inbox, stays on `PlayerModel`. The belongings are in one of these places:

| Where | Member | When |
| --- | --- | --- |
| At home | `PlayerModel.Belongings` | All of them while no world has them. During a visit, a fresh, empty set that collects whatever reaches home |
| In the world | `WorldModel.Custody.ByPlayer[playerId]`, a `BelongingsInCustody`: the `Belongings` and the custody token of the stay | While the player is in the world. In-world features change them here |
| On the way in | A `CheckIn`, kept in `PlayerCustody.CheckIn` | Until the world's answer has been applied |
| On the way back | A `CheckOut`, kept in `WorldModel.CheckOuts` | Until the player answers |
| The mirror | `PlayerCustody.BelongingsMirror` | A copy of what the world had in custody at its last save ([below](#the-mirror)) |

`BelongingsInCustody` never leaves the world. Outside it, the check-in, the check-out and the mirror each carry a copy of the
`Belongings`.

The player's side is `PlayerModel.Custody`, a `PlayerCustody` ([`CustodyModel.cs`](../SharedCode/Custody/CustodyModel.cs)): the
custody token of the current stay, the check-in until it is answered, and the mirror. `IsHome` is true when the belongings are
neither in a world nor on their way to or from one, and the player goes into a world only when it is, so at most one world has
the belongings at a time. `PlayerCustody` is checksummed like the rest of the player's model, so only synchronized server
actions change it ([below](#the-players-side-runs-on-synchronized-server-actions)).

The world's side is `WorldModel.Custody`, a `WorldCustody`: the belongings by player. It is `[ServerOnly]`, and
[`hidden-information.md`](hidden-information.md#how-the-model-splits-it) says what that means and how each owner's client
still gets its own entry.

## A visit, step by step

1. **A place.** The player's actor asks the world for a place, and the world reserves one under a new custody token
   ([`worlds.md`](worlds.md#joining-a-world) has the join itself).
2. **The check-in is made.** The player's actor associates the session with the world under that token, and queues
   `PlayerCheckIn`, which moves all of the belongings out of home into a `CheckIn` and keeps a copy of them as the mirror.
3. **The check-in is delivered.** The player's actor saves, and then asks the world (`InternalCheckInRequest`).
4. **The world takes the belongings.** If the check-in is new (`CustodyRules.DecideCheckIn`), the world puts the belongings
   into custody and sends the owner's client its copy. It saves, and then answers.
5. **The answer is applied** with `PlayerResolveCheckIn`, which clears the check-in.
6. **The visit.** In-world features change the belongings in custody with world actions. After each world save that changed
   them, the player's mirror is updated.
7. **The check-out is made.** As the player's session leaves the world or ends, the world removes the character and runs
   `WorldCheckOut`, which moves the belongings out of custody into a `CheckOut`.
8. **The check-out is delivered.** The world saves, and then asks the player's actor (`InternalCheckOutRequest`).
9. **The player takes the belongings.** The player's actor queues `PlayerAcceptCheckOut`, saves and answers, and the world
   drops its check-out. The action merges the belongings into home and ends the custody.

A player's character is in the world only while the world has the player's belongings in custody: it arrives once both the
session has entered and the world has accepted the check-in, and it leaves as the world checks the belongings out. So an
in-world feature never meets a character without belongings.

## The custody token

A `CustodyToken` ([`CheckInsAndCheckOuts.cs`](../SharedCode/Custody/CheckInsAndCheckOuts.cs)) identifies one stay of one
player's belongings in one world. The world makes one for each place it gives, and the same token keys the reservation and the
session in the world's admissions, the check-in, the belongings in custody, the check-out and the player's custody.

The world doesn't save for each token, so a crash can lose the tokens it gave since its last save. So a token carries an epoch
as well as a sequence number: each time the world's actor takes up the model, it starts a new epoch, so that tokens made after
a restart are newer than any made before, saved or not (`WorldCustody.StartNewEpoch`).

Deliveries are at least once: the same check-in or check-out can arrive several times, after a timeout or a restart of
either side. Neither side keeps a record of what it has handled; each decides a delivery by its token alone:

- **The world** (`CustodyRules.DecideCheckIn`) accepts again, changing nothing, a check-in of a stay it already has, in
  custody or on its way out. It answers `Stale` to one older than a stay it knows of, which is a late copy. It refuses a new
  one as `NoPlaceInWorld` if that join has no place or session left, and as `UnknownItems` if the belongings hold an item
  type that its config doesn't have
  ([`content-and-config-updates.md`](content-and-config-updates.md#an-item-type-that-the-world-doesnt-know)).
- **The player** takes a check-out only if its token is of the current stay (`PlayerCustodyRules.DecideCheckOut`). The world
  drops a refused one all the same.
- **Taking the check-out also settles the check-in** of the same stay, if its answer never came: the check-out proves that
  the world accepted it.
- **Each player-side action checks the token** and changes nothing unless the player's custody is still the stay it names,
  so one that runs twice brings the belongings home only once.

## Delivery

| | Check-in | Check-out |
| --- | --- | --- |
| Made by | `PlayerCheckIn`, on the player's model | `WorldCheckOut`, on the world's model |
| Delivered by | The player's actor, its one check-in (`DeliverCheckIn`) | The world's actor, each check-out on its own, by token (`DeliverCheckOut`) |
| Answer | `InternalCheckInResponse`, with a `CheckInOutcome` | `EntityAskOk` |
| Kept until | The answer has been applied, or the stay's check-out taken | Any answer |

Each side delivers what it makes at once, and again every `CustodyRules.RetryIntervalSeconds` seconds until it is
answered, never with two deliveries of the same thing in flight. The two actors' retries do a little more:

- **The player's actor** pokes the custodian world to check the belongings out while they are in a world that the
  player's session isn't in. The poke (`InternalCheckOutPoke`) is a one-way message, with no answer to wait for. It also
  wakes a world that stopped before it delivered its check-out. The actor pokes at once as it starts and as a session
  starts.
- **The world's actor** checks out the belongings of every player who has neither a session nor a place in it
  (`CheckOutUnattended`), such as after a reservation lapsed. It does the same as it starts, so a world that stopped with
  players in it checks them all out.

Only one failure of a delivery is final: the receiver doesn't exist, because it has no database row or is a world that was
never set up. A check-in to such a world is settled as `NoSuchWorld` and the belongings come home; a check-out to such a player
is dropped. After any other failure, a timeout above all, the receiver may have applied the delivery, so it is delivered again.

## The four rules

The actors' custody code keeps four rules ([`PlayerActor.Custody.cs`](../Backend/Server/Player/PlayerActor.Custody.cs),
[`WorldActor.Custody.cs`](../Backend/Server/World/WorldActor.Custody.cs)). A change to it has to keep them too.

1. **The giver saves before it delivers what it has made.** Otherwise a crash of the player's actor could undo a check-in
   after the world had accepted it, leaving the belongings both at home and in the world, and a crash of the world could undo
   a check-out after the player took it, putting a stack picked up just before leaving back on the ground as well as at home.
2. **The receiver saves before it answers.** The world saves a newly accepted check-in before answering, because the player
   drops its check-in, which carries the belongings, on the answer. The player's actor saves after queuing
   `PlayerAcceptCheckOut`, because the world drops its check-out, its last copy of the belongings, on the answer. The SDK
   saves queued synchronized actions with the model and runs them when it loads it, so the save holds the homecoming even
   before the action has run.
3. **A failed save crashes the actor rather than being retried.** Nothing catches the exception, so the actor never delivers
   or answers on the strength of state it couldn't save, and its next start is from its last save, where the giver still has
   the delivery to make.
4. **The ask never holds up the actor's mailbox.** An `await` in a handler holds the actor's mailbox, and the player's and the
   world's actors can ask each other at the same moment, a check-in one way and a check-out the other: two actors each
   awaiting an ask to the other would both wait until the asks time out. So the deliveries use `ContinueTaskOnActorContext`,
   whose callbacks run as messages of their own once the ask completes, and check again what they rely on, which may have
   changed meanwhile. A delivery also runs only after the current message (`EnqueueOnActorContext`), because it may save
   first, and a save can't run in the middle of an action.

## The player's side runs on synchronized server actions

The client runs the player's model too, and `PlayerCustody` is checksummed, so every change the player's actor makes to it is
a `PlayerSynchronizedServerAction` ([`CustodyActions.cs`](../SharedCode/Custody/CustodyActions.cs)), queued with the SDK's
`EnqueueServerAction` ([SDK docs](https://docs.metaplay.io/game-server-programming/custom-server-logic)). Such an action
doesn't run on the server's model at once: with a session, it runs a round trip after it is queued; without one, once the
actor has handled the current message.

So the actor keeps a note of the custody actions it has queued that haven't run
([`PendingCustodyActions.cs`](../Backend/Server/Custody/PendingCustodyActions.cs)), and its decisions read the model
together with it: a queued check-in keeps a second join from starting (`PlayerActor.IsHomeForJoin`), and in
[`PlayerCustodyRules.cs`](../Backend/Server/Custody/PlayerCustodyRules.cs), a queued action that settles the check-in
stops it being delivered again, and a queued homecoming counts as the end of the stay. The note is kept in memory only.
That is enough, because the SDK runs the queued actions saved with a model before the actor handles any messages, and
the actor saves before it answers on the strength of a queued action.

## What reaches home during a visit

As the check-in runs, home is left with a fresh, empty set of belongings. Anything that reaches home during the visit
goes into that set and stays there: nothing is forwarded to the world. In the sample, that is a mail's items or a
development grant.

Whenever belongings come home (a check-out taken, a check-in turned away, an operator's release), they are merged with what is
there (`Belongings.MergeIn`):

- the items are added to the inventory, each type up to `Inventory.MaxCount`; what doesn't fit is lost, and logged as an
  error;
- each garment is worn if its slot is free, and goes into the inventory otherwise;
- each of the two times becomes the more recent of its two values;
- each allotment is added unless it is there already.

A change of clothes at home is refused while the belongings aren't home, like a join, because the outfit is in the world. A
game that wanted a reward to reach a player in the middle of a visit would send it to the custodian world, as a world action
on the belongings in custody; the sample keeps mail at home to keep the sample simple.

## The mirror

The mirror (`PlayerCustody.BelongingsMirror`) is the player's copy of what the world has in custody. It is set at the check-in
and cleared when the belongings come home. In between, after each save, the world tells each player in it whose belongings in
custody the save changed what they now are (`WorldActor.TellMirrors`), and the player's actor applies it for the current stay
only. Because it is updated only after a save, the mirror never shows a change that a crash of the world could undo.

Game rules never read the mirror: the world's copy is the real one. It is for display and targeting, such as the LiveOps
Dashboard's player cards ([`dashboard.md`](dashboard.md)) and the player properties that segments use
(`PlayerModel.CountAnywhere`), and it is the last resort of an operator's release.

## When something goes wrong

| What happens | What follows |
| --- | --- |
| The world crashes with players in it | Their sessions end. The world starts again from its last save when something next messages it, such as a player's next session, whose start pokes it for the belongings. It checks everyone out, with the belongings in custody and its own state as of that save. The players lose what they did in it since that save ([`worlds.md`](worlds.md#the-worlds-life) has when a world saves) |
| The player's actor crashes | It starts again from its last save. Queued actions in the save run as it loads, a pending check-in is delivered again, and the custodian world is poked for the belongings |
| The world stops with check-outs undelivered (it emptied, or restarted onto a new config) | The check-outs are in its final save. It delivers them as it next starts, which the players' asks bring about |
| A check-in arrives after its session ended, or after the world restarted and lost the place | `NoPlaceInWorld`: the belongings come home, and the next session doesn't rejoin that world |
| A check-in goes to a world with no row | `NoSuchWorld`: the belongings come home |
| A check-out goes to a player that doesn't exist, or has been deleted | The world drops it |
| A world was restored from an older save | Its check-outs are of stays that have ended. The players refuse them, and it drops them |
| A player's saved state went back in time | The world answers `Stale`. The player drops its check-in without taking the belongings back, because the world may well have had them, and logs an error |
| The world exists but can't start, such as when loading it fails | The belongings of everyone who was in it stay in its custody until it starts again. The players' actors keep poking it for them, and their clients stay on the leaving screen. The operator's release refuses, because the world gives the belongings back once it starts |
| The world's row is gone | It can never give the belongings back. The player's actor keeps asking it, and the SDK logs each failure to start it as an error; the client stays on the leaving screen. Only an operator's release brings the belongings home |

`CustodyCrashTests` crashes each side at each step and checks that no item is lost or duplicated and that at most one place
has the belongings ([below](#tests)).

## The operator's release

The game doesn't delete worlds, so a world's row is gone only when something outside the game removed it, such as a hand
edit of the database. For that case the LiveOps Dashboard's player page has a Release button on its World card
([`dashboard.md`](dashboard.md)), which asks the player's actor to bring the belongings home
(`PlayerActor.HandleInternalPlayerReleaseFromCustodyRequest`). The actor refuses while the belongings are home, while the
check-in is unanswered (one to a missing world comes home by itself), while the world's row exists (a world that exists gives
the belongings back itself), and when there is no mirror.

Otherwise it queues `PlayerReleaseFromCustody`, counts the stay as ended at once, so that a check-out from that world could
never be taken as well, saves and answers. What comes home is the mirror, as of the world's last save that changed the
belongings, because that is all that is left of them. The release is written to the audit log.

## Adapting it

- **Put in `Belongings` everything an in-world feature touches**, and nothing else. Whatever is left out is changed from
  outside the world, and brings back the cross-entity exchange that custody avoids.
- **Write an in-world feature as a world client action on the belongings in custody.** It reads them from
  `WorldModel.Custody.ByPlayer`, which a client's copy lacks for other players, and implements `IBelongingsInCustodyAction`;
  [`hidden-information.md`](hidden-information.md) is how.
- **Keep the four rules**, and keep the player's custody changes in synchronized server actions that check the token.
- **Mind what waits at home.** A player-side feature that adds to the belongings during a visit adds them at home; one that
  needs all of them must require `PlayerCustody.IsHome`.

## Tests

The protocol's rules are unit-tested without a server. In the server's unit tests, `CustodyCrashTests` crashes each side at
each step of a check-in and a check-out, loses answers and delivers copies, and checks that nothing is lost or duplicated; and
`PlayerCustodyRulesTests` tests the player's actor's decisions. In the shared-code unit tests, `CustodyTests` runs the actions
on the server's copy and the clients'. The actors' own delivery, its retries and saves, is tested end to end, through the admin
API's development hooks:

- `CustodyDeliveryTests`: a refused check-in or check-out is delivered again until it is taken (the world's
  `checkInRefusal`, the player's `checkOutRefusal`); a world that stops with the belongings still in custody, after
  everyone has left it or by a crash (the world's `crash`), is woken by the player's actor's poke; and a player whose
  actor crashes right after delivering its check-in gets the belongings back once (the player's `crash`).
- `CustodyTests`: a player whose check-in the world keeps refusing (the world's `checkInRefusal`) stays on the entering screen,
  with no character in the world, until the world accepts the check-in.
- `LeavingTests` and `RejoinTests`: what the player sees while a world holds the belongings back (the world's
  `checkOutHold`). `LeavingTests` also has a world whose row is gone (`removeRow`): the player stays on the leaving screen
  until the operator's release brings the belongings home.
- `WorldCrashTests`: a world that crashes with a player in it (the world's `crash`).

The hooks, how a refusal fails a delivery and why a test refuses as few as it needs, are in
[`testing.md`](testing.md#test-hooks), and their clients in `WebClient.Tests/AdminApi.cs`.

## See also

- [`worlds.md`](worlds.md#joining-a-world): the join that a check-in is part of.
- [`hidden-information.md`](hidden-information.md): how world actions handle belongings that only some copies can see.
- [`dashboard.md`](dashboard.md#the-player-cards): the player cards that show the mirror, and the release.
