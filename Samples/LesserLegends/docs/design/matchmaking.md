# Matchmaking

How a player gets into a battle, and back into it after a reconnect.

Code: `SharedCode/Matchmaking/MatchmakingMessages.cs` (client messages), `Backend/Server/Matchmaking/` (the queue
and battle creation) and `Backend/Server/Player/PlayerActor.cs` (the player's side).

## Asking for a battle

The client sends `MatchmakingEnterRequest(solo, island)` to its own player actor. The actor builds the seat the player
would take now: the selected hero, its level, its equipped Deeds, the deck resolved to the owned card versions with
the test drive swapped in, and the test drive itself if it is in the deck. The seat asks for the island the request
names, as when the battle is started from an island on the Sea Chart, and for no island when it names none or the
hero's level does not open it. A seat without a hero or with a deck of the wrong size is refused with `Failed`, and so
is a solo request whose second hero has no valid deck.

If the account points at a battle, the player actor first probes it as on login
([Rejoining on login](#rejoining-on-login)). If the player still has a seat there, the request does not search. It
puts the player back in that battle and answers `Found`. Otherwise the pointer is cleared and the request goes on
as for a player with no battle. If a search is already running, it answers `Searching`, unless the queue's answer to
it is overdue: then that search ends, and the request goes on as for a player with no search
([When the queue does not answer](#when-the-queue-does-not-answer)).

The server reports the search with `MatchmakingStatusUpdate`:

| State | Meaning |
|---|---|
| `Searching` | Waiting in the queue. `WaitBound` is how long the queue holds the player before using the sidekick, or zero in the answer to a request repeated during a search. |
| `Found` | A battle was formed. The battle itself arrives through the battle pointer, not in this message. |
| `Idle` | The search ended without a battle because the player cancelled. |
| `Failed` | The request was refused, the battle could not be created, or the queue did not answer in time. |

## The solo path

With `solo`, the player actor creates the battle itself, and the player holds both seats: the selected hero in seat 0
and the player's other hero in seat 1. Each seat has that hero's own deck and level. The test drive applies only to
the selected hero. No queue is involved.

## The queue service

The queue is a single matchmaker entity (`MatchmakerActor`, entity kind `Matchmaker`, a singleton service). It
holds the queue in memory. Each ticket holds the seat and the time the
player joined. A player has at most one ticket, and queueing again replaces the old one.

### Pairing

Whenever a ticket arrives, a ticket leaves or a timer fires, the queue forms every battle it can. In each lane,
while two or more tickets are waiting, the two that have waited longest are paired, and the first becomes seat 0.

A request can name a lane (`MatchmakingEnterRequest.Lane`), and the queue pairs only tickets of the same lane. The
fill wait runs for each ticket alone in its lane. The game's client names one only when its page's `?lane=` does,
which the browser tests set so that tests searching at the same time are not paired with each other. Players name
none, and share one lane. The server honors a lane only when its `Matchmaking:AllowLanes` option is on, which only the
browser tests' server has (`e2e.toml`), and development features are on (`Environment:EnableDevelopmentFeatures`).
Otherwise every search waits in the shared lane, whatever it names. The Sea Chart shows a laned search like any
other, and a Join from another lane does not pair with it.

The queue does not look at heroes, levels or islands when pairing. Two players with the same hero can be
paired.

### The island is the lobby

A search that asks for an island is a wait at that island: the player's ship lies off it on the Sea Chart, and every
other player in port is told ([`sea-chart.md`](sea-chart.md#the-view)). The player who waited first is joined where
they wait: when two tickets are paired, the second takes the first one's island as its own vote
(`BattleMinting.JoinAtTheWaitersIsland`), so the battle is on that island, whatever island the second asked for.
A first player who asked for no island, or for one the second player's hero does not open, leaves the votes as they
are, and the island is settled between them as in any battle.

### Fill wait and the sidekick fallback

A ticket left alone for `Matchmaking:FillWait` is formed into a battle with the sidekick in
seat 1. The queue keeps one timer, for the soonest end of a waiting ticket's fill wait.

### Starting now

A player who does not want to wait out the fill wait presses Start now, and the client sends
`MatchmakingStartNowRequest`. The player actor forwards it to the queue (`InternalMatchmakerStartNow`), and the queue
decides as it does for a cancel:

- If the ticket is still in the queue, it is taken out and formed into a battle with the sidekick at once. A waiting
  ticket is always alone in its lane, because the queue pairs two tickets as soon as they are there.
- If the ticket has already been taken to form a battle, the request does nothing, and the player's answer is that
  battle.

If the player actor is not searching, it answers as it does to a cancel.

### Creating the battle

`BattleMinting.MintAsync` creates a battle entity with a random id and sets it up with the two seats. If the id is
already taken, it tries another id a few times. Any other error ends the attempt.
Only after the battle exists does the queue tell the players, with the battle id or, on failure, with none. A
battle is never announced before it exists, so a restart of the queue service loses waiting tickets but never a
battle. A player whose ticket was lost is freed when the answer is overdue, and can queue again.

### When the queue does not answer

Each answer names the search it answers by the time its ticket arrived, so the player actor tells the answer to the
running search from a late answer to one that has ended.

A co-op search whose answer has not come by the end of the fill wait plus `Matchmaking:AnswerMargin` is overdue. The
margin covers the longest that forming the battle can take, with its retries and the timeouts of its asks, so a queue
that holds the ticket answers before then. The player actor ends an overdue search with a timer, and the player gets
`Failed`, or when the player asks for a battle again first. Either way the ship goes back to port, and the ticket is
cancelled at the queue in case the queue still holds it. This frees a player whose ticket the queue lost, as when the
queue service restarts.

The queue may still form the battle after the search has ended. The late answer seats the player if the account has
no battle, because the battle holds the player's seat, and the partner would otherwise wait for a player who never
comes. The client takes `Found` after `Failed` like any `Found`. If the player has started a newer co-op search by
then, that search ends and its ticket is cancelled, so the player is never given a second battle: should the queue
form one first, its answer finds the player seated. The player keeps the battle it has and declines the other one,
which gives the player's seat to the sidekick at once, so the partner does not wait out the muster
([`battle-rules.md`](battle-rules.md#muster)). A late answer without a battle changes nothing.

### The sidekick seat

`BattleMinting.SidekickSeat` builds the CPU partner's seat: the first hero in `Heroes.csv` that the player is not
playing, at the player's level, with that hero's first `DeckSize` level-1 base cards, no upgrades, and the Deeds a
hero of that level would hold by leveling from 1 ([`player-progression.md`](player-progression.md#deeds)). The
sidekick casts no island vote, so the player's vote decides the island.

## Cancelling and the cancel race

The client sends `MatchmakingCancelRequest`. The player actor forwards it to the queue, and the queue decides:

- If the ticket is still in the queue, it is removed, and the player gets `Idle`.
- If the ticket has already been taken to form a battle, the cancel does nothing, and the player's answer is the
  battle.

The player actor's answer always comes from the queue, so a player can never be both cancelled and seated. If the
player actor is not searching, it answers at once with `Found` when the account has a battle and `Idle`
otherwise, so a client that thinks it is searching can stop.

A player who closes the game while searching leaves the queue the same way.

## The battle pointer

The player model has `CurrentBattle`, the id of the battle the account has a seat in. It is server-only: the
client never reads it. The client learns of a battle when the player actor associates the battle with the
session on client slot `ClientSlotGame.Battle`. The association makes the battle part of the session, and the
client attaches to it ([`battle-client.md`](battle-client.md)).

When a search ends with a battle, the player actor sets the pointer, adds the association, persists the account,
and answers `Found`. If the account already points at a different battle, the player keeps the first and declines
the new one ([above](#when-the-queue-does-not-answer)).

The pointer is cleared when the account records that battle's result
([`player-progression.md`](player-progression.md#applying-a-battle-result)), when the battle refuses the association, or
when a probe finds that the battle is gone or that the player left it for good.

The player's ship on the Sea Chart follows the search and the pointer: it is searching while the player waits in
the queue, and in a battle while the pointer is set ([`sea-chart.md`](sea-chart.md)).

`BattleDismissRequest` removes the association from the session but keeps the pointer. A player who dismisses a
running battle still holds the seat, and asking for a battle returns them to it.

## Rejoining on login

When a session starts and the account points at a battle, the player actor probes the battle
(`InternalBattleProbeRequest` with the player's id). The battle answers whether the player is still a participant. A
player who sent `BattleLeaveRequest` is not a participant any more
([`battle-entity.md`](battle-entity.md#presence-and-grace)). If the player is a participant, the actor associates the
battle with the new session, and the player is back in the battle. Battles are not persisted, so a battle that is over
has no model when the probe starts its host again. The host refuses the probe with the SDK's
`InternalEntityAskNotSetUpRefusal` and stops at once. When the battle refuses or does not answer, or the player is not a
participant, the pointer is cleared.
