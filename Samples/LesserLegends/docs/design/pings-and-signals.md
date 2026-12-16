# Signals

The two players of a co-op battle play their heroes at the same time, so they need a quick way to point things out
to each other. A signal does that: a **ping** marks a hex for a few seconds, the **partner's pointer** shows which
hex the partner's mouse rests on, and the **partner's raised card** shows which card the partner is about to play.
The CPU sidekick signals too, so a player who got the sidekick sees it play like a partner.

Signals carry no rules. The battle never reads them, the sidekick never reacts to them, and nothing about them is
kept.

Code: `SharedCode/Battle/BattleSignals.cs` holds the kinds, the messages and the checks the host and the clients
share. The host's relay is in `Backend/Server/Battle/`.

## What the players see

- **A ping** is said by the hero who pinged, as in a comic, and marks its hex on both players' boards. All of it
  lasts a few seconds and fades.
  - **The word.** A speech balloon over the hero says what the ping asks: **Attack!** on an enemy, **Help!** on a
    hero, **Here!** anywhere else. The kind follows from what stands on the hex as the pinging player's board shows
    it, so one gesture makes every kind.
  - **The hex** is what matters, so it is marked to be seen at a glance: it fills with the hero's color, pulsing,
    inside a thick outline drawn over whatever stands on it, a pin in that color drops over it, above the head of a
    figure there, and dashes march to it along the ground from the hero who pinged. The board reads "this hero
    says Attack! at that hex".
  - **The balloon's tail points at the speaker**, not at the hex. The dashes and the color tie the two together,
    and a tail drawn across the board would cross figures and other balloons.
  - **The balloon follows its hero** as the hero moves, and stands in place of the hero's name tag while it shows.
    A new ping by the same hero replaces its last, balloon and mark. Two balloons that would meet stand side by
    side, or one above the other where there is no room beside. They stay inside the part of the board the panels
    leave free, so on a phone held sideways they never cover the hand.
  - **The sidekick's and the bots' pings** show the same way.
- **The partner's pointer** is a turning ring in the partner's hero color on the hex the partner's mouse rests on. It
  goes when the partner's mouse leaves the board. A finger does not hover, so a partner on a touch screen shows none.
- **The partner's raised card** is a small copy of the card the partner's mouse rests on in their hand, or that they
  drag, or that a tap raised, standing beside the partner's plaque with an "Eyeing" badge, while the partner's hero
  acts and so could still play it. It goes when the card is lowered: the mouse leaves the hand, another card is
  tapped, or the card is played.

A player sees their own ping at once. The partner sees it once their board has played what came before it: a ping is
made on the battle as it stands, and a board still playing back the last moves would show it on a hex the figure it
names has not reached yet, such as **Attack!** on an empty hex. A ping never holds input.

## How a player signals

| The player wants to | Mouse | Touch |
|---|---|---|
| Ping a hex | Alt-click it (Ctrl-click and Cmd-click work too) | Tap the signal button, then the hex |
| Show the partner where they look | Rest the pointer on a hex | Nothing |
| Show the partner the card they are about to play | Rest the pointer on it, or drag it | Tap it once, which raises it |

The signal button sits next to the game menu's button and shows only in a battle with a human partner. It arms one
ping: the next tap or click on the board pings that hex instead of acting, and the button turns gold while it is
armed. Tapping the button again disarms it. A modifier click never acts, so a ping can never also move or attack. A
figure's standee stands up over the hexes behind its own, so a ping that lands on a standee goes to that figure's hex,
not to the hex behind it.

## Why signals are messages, not battle actions

The battle's model is the shared, checksummed state that the host advances one action at a time
([`battle-entity.md`](battle-entity.md#the-host-owns-the-timeline)). A signal could be stored there in a field left out
of the checksum, as the Metaplay "battler" sample did for its deploy indicators. It is not, because a timeline action is
no faster and costs more:

- **No faster.** The host runs and flushes an action as soon as it publishes it, and a client in the battle's
  playback mode runs an arriving action on its next frame. A message takes the same route, from the client through
  its session to the battle and back, with the same frame on each end.
- **The sidekick would stall.** The sidekick's next decision is tied to the model's action count, so every action
  drops the decision and arms it again with its full delay. A partner who pings often would keep the sidekick from
  ever acting.
- **The screens would redraw.** Every action makes the client follow the battle and repaint the battle screen.
- **Intents would need an exception.** Clients may not publish actions here, so a ping would travel as an intent,
  and the code that matches actions to the player's own pending intent would have to skip it.

The SDK's unsynchronized actions do not help either: they exist only on the player's own timeline, sent by the server
to that player's client, not between the players of a multiplayer entity.

A message skips all of that. The cost is that a signal sent while a client is reconnecting is lost, which does not
matter for a mark that lasts seconds.

## The relay

A client sends its signal to the battle on the battle's entity channel. The host checks that the sender holds the seat,
that the battle is past the muster and not over, and that the hex is on the island, and charges the seat's budget
(`SignalBudget`). It then sends the signal on to the other players, without touching the model. A signal that fails a
check or is over budget is dropped without a reply: the sender has already drawn its own ping, and a refusal would only
add traffic. The receiving client draws the pointer and the raised card at once, and a ping through
`BattlePresenter.ShowPartnerPing`, outside the presenter's event queue, so the events after it do not wait for it.

The budget lets a seat send a burst of pings and then a slow steady rate, and the pointer and the raised card a
steady stream each, on budgets of their own. The client sends the pointer and the raised card only when they change,
and no faster than a set rate, keeping the latest for the next send. A raised card carries the card and no hex, and
the host relays it only if the card is in the seat's hand.

The host keeps each seat's last pointer and raised card, shows them to a player who joins, and owns their end: it takes
a person's away when they disconnect or when the other seat goes to the sidekick, since that person's client then
sends nothing more, the sidekick's when the seat's player takes it back, a raised card once it has
left the hand, and every one when the battle ends, so a partner's screen never keeps a pointer or a card that nobody is
behind. The client lowers its own raised card too once the card has left the hand.

In a solo battle the player holds both seats and there is nobody to tell, so the client sends nothing and the button is
hidden. In a battle with the sidekick the button is hidden too, because the sidekick does not read signals, and so it is
once the partner's seat has gone to the sidekick.

## The sidekick and the bots

The sidekick announces what it is about to do, as a person would. The host arms each of the sidekick's decisions with
a delay (`Battle:SidekickDelay`), so that a person can follow it. When it arms one, it works the decision out at once
and signals it with `BattleSignals.Announce` and `BattleSignals.AnnounceCard`: it raises the card a decision plays, and
for a decision that picks a hex it points at that hex and pings it, **Here!** for a move and **Attack!** or **Help!**
for a target. The decision runs when the delay is up, so the signal comes first and the action follows, as a
partner's does. A decision armed again for the same hex, because the other player acted meanwhile, is not pinged again.
A decision that picks no hex takes the pointer away, one that plays no card lowers the card, and the end of the
sidekick's turn does both. The host sends these signals itself, so they pass no budget. This
covers both kinds of sidekick seat: the computer partner and a seat whose player left.

The bot client (`metaplay dev botclient`) plays the same policy, and in a battle with another player it announces the
same way: it sends the raised card, or the pointer and the ping, and sends its intent a moment later. A bot in a battle
of its own signals nothing.

## Deferred

- **Choosing the kind.** A wheel on a held modifier, to ask for something the hex does not imply, such as "Danger" or
  "Wait".
- **Claims that last.** "I'll take this one" on an enemy for the rest of the turn. A client that joins would need the
  current claims, which the host could keep outside the model and send when the session starts.
- **A sidekick that reads signals.** That would make signals part of the rules, so they would have to become
  checksummed actions sent as intents.
