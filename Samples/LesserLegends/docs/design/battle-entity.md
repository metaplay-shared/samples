# The Battle Entity

How one battle runs on the server and reaches the clients. The rules themselves are in
[`battle-rules.md`](battle-rules.md).

Code: `SharedCode/Battle/` (the model and rules every copy runs) and `Backend/Server/Battle/` (the host).

## Why the battle is ephemeral

A battle is a Metaplay multiplayer entity (`BattleActor`, entity kind `Battle`) that lives only in memory. It is
never written to the database. A battle lasts a bounded number of rounds, and nothing in it matters after it ends
except the result. The result is recorded on each player's account, which is persisted. If the server node that hosts a
battle restarts, the battle is lost, and each player's account clears its pointer to it on the next login
([`matchmaking.md`](matchmaking.md#rejoining-on-login)).

Each battle gets a fresh random entity id when it is created.

## The model

`BattleModel` holds the whole battle, and both seats see all of it, including each other's hands and draw piles.
The heroes are the first figures on the board, so a hero's figure id equals its seat. `ActionCount` counts the
actions executed so far.

The island map is not in the model. It is parsed from the island's config row and cached beside it.

## Phases

| Phase | What the battle waits for |
|---|---|
| `Muster` | Every human seat's player arrives, or declines the battle and leaves the seat to the sidekick. Nobody chooses anything here. |
| `Heroes` | The party turn. Both heroes play cards at the same time, until each player ends the turn. Retreat calls happen here. |
| `Enemies` | Nothing. The enemies act with no input. |
| `Ended` | Nothing. The result is delivered to the accounts. |

The action that ends the second hero's turn also runs the whole enemy phase and opens the next round's party turn,
or ends the battle. `Enemies` is a phase inside that action, and a client sees it only through the events the
action emits.

## The host owns the timeline

Only the battle actor writes the battle's timeline. A client never sends an action. It sends an **intent**, a
`BattleIntentMessage` on the battle's entity channel. The message names the seat it is for, and the host refuses
it unless the sender holds that seat. The host checks the intent against the model as it stands
when the intent arrives. An accepted intent is published as a `BattleSeatAction`, and every client replays it. The
action is its only answer. A refused intent gets a `BattleIntentRefused` reply with the client's request id and a
reason. `ValidateClientOriginatingAction` returns false, so an action a client sends directly is always refused.

## Intents and actions

An intent (`BattleIntent`, all in `SharedCode/Battle/BattleIntents.cs`) has two methods. `Check` says whether the
seat may do it now. `Apply` changes the model, and is only called after `Check` passed on the same state.

Each hero's card in play and step are its own, so the two seats' intents never wait on each other. An intent from a
seat whose hero has ended its turn is refused with `NotYourTurn`. `EndTurnIntent` is the exception: it ends every
hero the player plays that is still acting, so it is accepted from either seat of that player. The sidekick policy
plays one hero at a time, so it ends one hero's part of the turn with `EndHeroTurnIntent` instead.

Besides `BattleSeatAction`, the host publishes actions of its own (`SharedCode/Battle/BattleActions.cs`) for
presence, deadlines, covering seats and result delivery. All of them are `LeaderSynchronized`, and each has a
`Check` that the host runs before publishing. Every copy of the battle runs it again before the action, and an
action that does not apply returns `BattleAction.Refused`.

## Seeds are drawn by the host

The rules contain no randomness of their own. Each `BattleSeatAction` carries a 64-bit seed the host draws when it
accepts the intent, and so does each host action that can end the muster and start the battle. The rules draw
from a generator seeded with it. The only random draws are the cards heroes draw and the island pick at the end of
the muster. Because the seed is chosen after the intent arrives, a client cannot know which cards a hero will
draw before it commits to the play, and every client still replays the same draw. The runtime option
`Battle:FixedSeed` replaces the random seed with a fixed one for tests. The server ignores it unless development
features are on (`Environment:EnableDevelopmentFeatures`, on by default only in local and development environments),
so that battles elsewhere stay unpredictable.

## The model clock and deadlines

The model ticks at a fixed rate, and the tick does nothing. Its only use is to give the model a `CurrentTime`
that every client agrees on. When the rules open a decision, they stamp a deadline on the model:
`Pacing.DeadlineAt = CurrentTime + duration`, with a `DeadlineKind` of `Muster` or `Turn`. The durations
come from the host at setup (`BattleTimings`), because pacing is a server setting and not a rule. Durations of
zero mean no deadlines, which is what unit tests use.

When one player holds both seats, the turn deadline is twice as long, because that player plays two heroes.

The turn deadline also gets the **presentation allowance** (`Battle:PresentationAllowance`) added. The
host publishes a whole enemy phase in one action, and the client then spends a few seconds animating it. The
allowance gives that time back to the player. It never holds input and never delays publication. The muster
deadline has no allowance.

The host keeps one timer for the earliest stamp it must act on: the deadline, a grace clock, or the next result
delivery attempt. When it fires:

- **Muster deadline:** `BattleDeadlineLapsed(Muster)`. If no human seat ever arrived, the battle ends as
  `Abandoned`. Otherwise the sidekick covers the human seats whose players never arrived, and the battle starts.
- **Turn deadline:** if a retreat call is waiting for an answer, `BattleDeadlineLapsed(Turn)` ends the battle as
  `Retreated`. Otherwise the sidekick policy plays out every hero still acting, which ends its turn. The next
  round's party turn gets its own clock.

A timer is never cancelled. A timer that fires for a stamp that is no longer the earliest does nothing. If a stamp
lapses without changing the battle, the host logs a warning and looks again shortly after.

The durations and the other options named below are in `BattleOptions` (runtime options section `Battle`).

## Seats

A battle always has two seats. Seat 0 is the player who queued first. In a solo battle one player holds both seats
(`IsOnePlayer`), one for each of their heroes. That player arrives at both, leaves both, and has both seats held on a
disconnect, and their account gets one result that names both heroes.

- **Human.** A player's seat. Its intents come from that player's client.
- **Sidekick.** The CPU partner of a player whose co-op search found nobody, or who chose Start now. The host plays it with the sidekick
  policy.
- **Covered.** A human seat the sidekick policy is playing because its player left or stopped answering
  (`IsCovered`). `IsBotDriven` is true for sidekick and covered seats.

The host plays every bot-driven seat. After each change it checks whether the battle is waiting for such a seat and
schedules one decision after `SidekickDelay`, so a person can follow it. The delay starts once the players' boards are expected to have shown what came before: the host
resolves an action at once, such as a whole enemy phase, while a board plays its events back one beat at a time. The
host counts `BoardPlaybackPerEvent` for each event the actions emit, up to `BoardPlaybackLimit` ahead, and waits that
out first. Otherwise the sidekick would be seen doing its whole turn at once as the board catches up. A decision
dropped because someone else acted keeps its time when the same seat decides again in the same phase of the round,
with a short minimum for the new announcement to show, so a quick partner cannot keep putting the sidekick off. A
scheduled decision is tied to the `ActionCount` it was made for, and is dropped if anything else happened first. When
it schedules a decision, it signals it to the players first, pointing at and pinging the hex it picks, so the sidekick
shows what it is about to do ([`pings-and-signals.md`](pings-and-signals.md#the-sidekick-and-the-bots)).

## Presence and grace

When a seated player's session subscribes, the host publishes `BattleSetPresence(connected)` before the snapshot
is taken, so the joining client sees itself as connected. A returning player gets the seat back: the cover and
the grace clock are cleared.

When the session ends, the host publishes `BattleSetPresence(disconnected)` and starts a grace clock of
`DisconnectGrace`. When the grace runs out, `BattleCoverSeat` hands the seat to the sidekick policy. If the
covered seat was the one a retreat call was waiting on, the retreat goes through.

A player who leaves on purpose sends `BattleLeaveRequest`, and the seat is covered at once. The sidekick policy
keeps that seat for the rest of the battle. The host refuses any later session of that player, and answers the
player actor's probe with "not a participant", so the account drops its pointer to the battle
([`matchmaking.md`](matchmaking.md#the-battle-pointer)). The result is still offered to the account when the
battle ends.

## Result delivery and acknowledgement

When the battle ends, the host offers the result to the account of each human seat with an
`InternalBattleRecordResultRequest` to the player actor. When the player actor replies, the host publishes
`BattleSetResultAck` for each seat that player holds. Seats that have not acknowledged are offered the result again
every `ResultRetryInterval`, up to `ResultDeliveryAttempts` attempts in total. After that the host logs an error, stops
offering and releases its wakelock.

The host does not wait for the replies in its message handler: it goes on handling messages while the offers are
out. A player actor that is starting a session asks the battle whether the player is still seated, and takes the
offer only after the battle has answered. A host that waited for the reply could not answer, and both asks would
time out.

The player actor records each battle once, however many times it is offered
([`player-progression.md`](player-progression.md#idempotency)), so the battle can safely offer the result again
after a timeout.

A wakelock keeps the battle alive while it delivers, for `ResultRetryInterval × (ResultDeliveryAttempts + 1)`, so
the result reaches the accounts even if both players close the game on the results screen. A battle that ends
while its host is already stopping gets no wakelock, so its results go out only until the host stops.

## The Sea Chart

Once the muster has picked the island, the host reports the battle to the Sea Chart after each change that alters
what the chart shows: the round, the score and its tier, the kills, which heroes are down, the boss, and the end.
Each report is a one-way message that carries the whole battle, so a chart that lost its state learns the battle
again from the next one ([`sea-chart.md`](sea-chart.md)).

## When everyone leaves

After each change the host checks whether any person is still playing. If the battle is past muster and every
human seat is both covered and disconnected, the host publishes `BattleAbandon`, which ends the battle as
`Retreated`, so the players keep the score they earned. During muster this check does not run, and the muster
deadline decides instead ([above](#the-model-clock-and-deadlines)).

The actor shuts itself down `ActorLinger` after its last subscriber leaves. It also waits `ActorLinger` for its
first subscriber.
