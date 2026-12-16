# The Client and the Battle

How the web client finds a battle, attaches to it, plays its events back and sends the player's choices. The code
is in `WebClient/Services/`. What the screens show is in [`screens.md`](screens.md), the 3D board in
[`3d-views.md`](3d-views.md), and the client's platform (connection, frame loop, styles) in
[`../web-client.md`](../web-client.md). The screens reach the battle through `BattleService`, which sends intents
and never changes the battle itself.

## Searching for a battle

The search is one state on the client (`SearchFlow`), from the press of Play until the battle attaches.

- **The request follows the player's actions.** `MetaplayClientService.FindBattle(solo)` shows the search at once
  and sends the request after the player actions executed before it, so the server builds the seat from the hero,
  island and deck the player last chose.
- **Each `MatchmakingStatusUpdate` is read against the stage it arrives in.** The answer to the press does not undo
  a cancel pressed before it arrived. `Found` keeps the search up until the battle attaches, since the battle
  arrives through attachment and not through this message ([`matchmaking.md`](matchmaking.md#the-battle-pointer)).
- **A stage that waits gives up after a few seconds**, whether it waits on the server or on the battle to attach.
  An unanswered cancel counts as done, and anything else shows the failed search's message.
- **The loadout is locked while a search is up** (`SearchFlow.CanChangeLoadout`), and while a failed search's
  message is ([why](screens.md#searching-for-a-partner)). A search the client gave up on unlocks it while the
  server may still hold the search. That is accepted: the give-up covers a server that stopped answering.
- **The partner is revealed from the battle.** When a co-op battle attaches, the search holds it off the screen for
  a moment (`SearchFlow.RevealHold`, the `PartnerFound` stage). The partner is read from the attached battle's
  seats, the one this client does not hold, so the server sends nothing new for it.

**The entrance** (`BattleEntry`) then opens the battle. The home screen keeps the screen through the chart's flight
and the closing of the cover (`BattleEntry.HoldsHome`). Once the cover has closed, the battle screen opens under
it, and the cover opens when the board has drawn its first frame, or after a time limit, so a slow device never
stays on the cover.

## Attachment

The client never asks for a battle by id. When the player actor associates a battle with the session, the SDK
starts the battle sub-client, which creates a new `BattleClientContext` with the battle's snapshot. The context
registers the refusal listener and calls `BattleService.OnAttached` in its constructor, before any buffered message
is delivered. `OnAttached` sets this player's seats (`MySeats`, both in a solo battle) and the seat being
controlled (`Seat`), makes the service the model's client listener, and resets the presenter to the snapshot. When
the battle leaves the session, `OnEntityDetached` clears the service.

A reconnect creates a new context, so the screens rebuild from the new snapshot.

**In a solo battle** the player switches the controlled seat. The service switches it by itself in one case only:
when the controlled hero is not acting and the other is, as when the controlled hero is down. It does so after an
action, once the presenter has caught up. The board marks the controlled hero through
`BattlePresenter.SetControlled`.

## From events to the board

The rules emit a `BattleEvent` for everything they resolve (`SharedCode/Battle/BattleEvents.cs`). `BattleService`
receives each event as the model's client listener and passes it to `BattlePresenter.Enqueue`.

**The model is always ahead of the board.** The host publishes a whole enemy phase in one action, so one action
can carry dozens of events. The presenter plays them back in order with a short wait for each, so every change
of health, position or score is visibly caused by something.

- **The board always catches up.** A long queue plays faster, and the enemy phase plays at a faster pace than the
  party's turns (`PlaybackPace`): the player only watches it, and it grows with every wave.
- **The board and the model cannot stay apart.** When the queue is empty, the presenter rebuilds everything it
  shows from the model. An event the presenter cannot draw is logged and skipped, and the rebuild corrects the
  board.

The presenter keeps a `BoardState` and serializes it for the board
([`3d-views.md`](3d-views.md#the-state-the-board-draws)). `Version` goes up on every change to it, and after each
render the battle screen sends the board the state only when `Version` changed.

### The screens draw the battle as shown

Everything the screens draw around the board (the hands, the plaques, the card plays left, the round and the
screen's `data-phase`) comes from `BattleService.Shown`, the battle as the board is showing it, not from the model
itself (`BattleService.LiveModel`).

With each event it queues, the presenter stores a copy of the model as it stood when the rules emitted that event.
While the event plays, `Shown` is that copy. Once the queue is empty, `Shown` is the model itself. So while the
last enemy turns of a round play back, the screen still shows the enemy phase, and the next party turn's cards
appear once the round's start has been played back.

This holds only because the rules emit each event once the model shows what the event says. `EventStateTests`
checks that: for each event type it states what the model must show, and an event type without such a statement
fails it.

Three things read the model itself:

- **What may be sent.** The model decides ([below](#input-waits-for-the-presenter)).
- **The controls for this player's own hero**, while nothing holds input.
- **The deadline countdowns**, which count down the model's own deadline.

## Input waits for the presenter

While the presenter has an event queued or playing that changes what this player can choose (`HoldsInput`), the
screen takes no battle input. A player must see what happened before choosing what to do next. The deadline's
presentation allowance pays for this wait ([`battle-entity.md`](battle-entity.md#the-model-clock-and-deadlines)).

**Every event holds input except the partner's play:** the events of an intent from a seat this player does not
hold, up to the point where the action leaves the party turn. The heroes act at the same time, so the player keeps
acting while the partner's cards play back. The battle tells its listener which action is starting
(`OnActionStarting`), and `BattleService` passes each event to the presenter with whether it holds input.

- A partner's retreat call holds input, because it asks this player to answer. So do the enemy phase and the next
  round's start that follow in a partner's action that ends the party turn.
- An event that holds input never waits behind the partner's play. When one arrives, the presenter plays what is
  left of the partner's play at once. Only the partner's beats are cut short.

**While input is free, the controls for this player's hero read the model itself**, not `Shown`: the hand, the
cards left, the step and its choices, and End turn. Everything else on the screen still comes from `Shown`.

- The partner's play cannot change this player's hand or cards left, and an action of this player's that emits no
  event changes only the model. The copies stored with the partner's events are older than such actions, so drawn
  from `Shown`, a card this player has already finished would come back into play.
- The partner's play can change a step's choices: the partner's hero leaves a hex, or the partner fells or pushes
  an enemy. The choices are listed from the model, so every highlight sends an intent the host accepts. Until the
  board has played the partner's move, a highlight can sit where the board still draws the partner's hero or the
  enemy.
- While an event that holds input waits behind the partner's play, the controls read the copy stored with that
  event (`HeldAhead`), because the model itself can already be in the next round.

### Choices and clicks

Every control of the battle screen goes through `BattleInput`, and its decisions are plain functions in
`BattleInputRules`, tested without a browser.

- **The screen takes input only while nothing is pending:** no event that holds input is waiting or playing, and
  the last intent is answered.
- **A control is enabled** when the screen takes input and `BattleService.CanSend(intent)` passes (`BattleSeatRules`),
  which runs the intent's own `Check` against the replicated model. The host runs the same check, so an intent the
  client allows is refused only if the battle changed in between. A refusal is stored as `LastRefusal` for the screen to
  show.
- **The step's choices are listed in one place**, `Choices()`: for each hex, the intent a click on it sends. The
  highlights and the click handling both come from that list. It is listed again only when the model's action
  count changes or the screen starts or stops taking input, because listing the moves floods the map.
- **A click on the board** sends the intent of a hex the current step offers. A click on another hero controls
  that hero, but only while nothing is pending: until the answer and its events are in, the next step's choices
  are not listed yet, and a click meant for one of them, such as a heal on the partner after an attack, must not
  switch heroes. The screen tells the board what each click did, so a tap that did nothing inspects the figure
  tapped.

### One click sends one intent

`BattleService.Send` gives every intent a request id. Until the host answers it, `IsAnswerPending` is true and the
screen takes no turn input. The host puts the request id into the action it makes from the intent
(`BattleSeatAction.RequestId`), and the answer is either that action or a `BattleIntentRefused` with that request
id.

Each client numbers its intents itself, so only an action for a seat this player holds can answer one: the
partner's actions are left out by their seat, and the sidekick's carry no request id. If no answer arrives within
a few seconds, the screen stops waiting, repaints and takes input again, so a lost answer cannot lock the player's
turn. An answer that arrives later still answers only its own intent.

## Countdowns come from the model clock

`BattleService.SecondsLeft` is the time to `Pacing.DeadlineAt`, measured against `BattleClientContext.ModelNow`:
the model's current time plus the time since its last tick was shown, capped at one tick. The device's clock is
never used for a battle countdown, because it can be wrong by minutes.

The search panel's countdown is different: it adds the server's `WaitBound` to the device's clock when the status
arrives, which depends only on the device's clock running at the right speed.

## The tally's numbers

`BattleTally` computes what the [tally](screens.md#the-post-battle-tally) shows once, from the battle and the
account. The account may already hold the battle's record when the tally opens, or may not yet, so the values
before the battle are worked back from the result when it does. `TallyMath` holds the counting and the level bar's
arithmetic, which `TallyMathTests` covers without a browser.
