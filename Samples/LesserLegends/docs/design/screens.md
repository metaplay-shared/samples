# The Screens

What each screen shows the player, and why. The screens are Razor components under `WebClient/Components/`. How the
client follows a battle behind them is in [`battle-client.md`](battle-client.md), how a player acts on them in
[`input.md`](input.md), how they are laid out in [`../screen-layout.md`](../screen-layout.md), and how they look in
[`visual-identity.md`](visual-identity.md#interface-language).

Which screen the page shows follows from two things: whether a battle has taken the screen, and whether the deck
screen was asked for (`ScreenChoice`). An attached battle takes the screen once the partner's reveal and the
entrance are done, and drops the deck request, so the player comes back from a battle to the home screen.

## On every screen

**The menu.** A menu button sits in the top-right corner (`GameMenu.razor`). Its panel holds the player's profile: the
name, the player id, which can be copied for a report, and the connection to the game server. Under that are the rare
actions: on the home screen Install, where the browser can install the game and it is not installed yet, the History
of past battles and resetting to a new player, and in a battle leaving it, in red. Leaving and resetting ask before
they act, because neither can be undone. Each screen draws its own menu, so a question left open goes with its screen.

**The ability card.** Every screen draws a card with `CardView.razor`, and sets only its width (`--card-w`). How the
card is built is in [`ui-style-guide.md`](ui-style-guide.md#the-comic-print).

## Home

`HomeScreen.razor` is the title screen. The 3D Sea Chart fills it, so other players' ships and battles are the
first thing seen ([`sea-chart.md`](sea-chart.md#the-view)). A panel down the left side holds everything to do. On
an upright screen it lies along the bottom, under the chart.

- **The hero shelf.** Over the hero's panel, at the foot of the side panel, the player's heroes stand as 3D cardboard
  standees, the same pieces as on the board, turning slowly. The selected standee is as large as the panel's height
  and width allow. The selected hero stands in the middle, lit by a beam of light, and the heroes
  beside it stand partly behind it at the panel's edges. Clicking another hero, dragging the shelf or the arrow
  keys pick another, and the shelf slides to it. The selected hero shows its level and its progress to the next.
- **The hero's panel.** Under the shelf, one panel says who the selected hero is and how they play, and what their
  trait does in plain words, with the exact rule in its tooltip. It shows their health and gold, and a gear, marked
  with the upgrade points there are to spend, that opens the deck screen, where the Deeds are too. Every hero has
  the same slot and the panel has one size for every hero, so picking a hero moves only the shelf.
- **Play.** The Play button in the bottom right corner of the screen, over the chart, is the first thing to press.
  It looks for a partner with the hero and deck saved in the account, on any island, so nothing has to be chosen
  first. An island is picked, and solo play started, from an island's window on the chart
  ([`sea-chart.md`](sea-chart.md#the-islands-window)).
- **What is left out.** The game's name is not on the panel: the loading screen, the tab and the app's icon carry
  it. The player's name and the History are in the menu, since they are rarely needed.

Down the side of a landscape screen the panel never scrolls, because the shelf takes the height the rest leaves
it. Along the bottom of an upright screen it scrolls when it must.

### Searching for a partner

While Play looks for a partner, a slim panel at the foot of the side panel shows the party being formed: the
player's hero in one seat, the open seat pinging for a partner, the countdown until the sidekick joins, and two
buttons under them: Cancel, and Start now in gold, which stops waiting and starts the battle with the sidekick at once
([matchmaking](matchmaking.md#starting-now)). It is a panel and not a dialog so the chart stays in view, where the
player's ship sails to its island and the partner's sails in. The panel is the same without the chart, so offline
mode, the lite chart and reduced motion lose only the view. A solo battle needs no queue, so it opens no panel: Play
reads Starting.

When a partner is found, the battle is held off the screen for a moment and the panel shows who the partner is: the
open seat becomes the partner's portrait, and the status says who joins with which hero, or that the hero joins as
the sidekick.

While any search is up, and while a failed search's message is, the home screen is inert and the deck screen does
not open: the hero, the island and the deck do not change. The battle is set up from what the server read at the
press of Play, and the chart's ship shows the selected hero, so a change in between would show one hero and play
another.

### Into the battle

A battle that a search started opens through one transition, after the partner's reveal in co-op and at once in
solo. The Sea Chart's camera flies in to the battle's island, speeding up as it goes, and an iris of ink with a
gold rim closes on the island as the camera arrives, with a band of halftone dots at its edge. The battle screen
opens under the closed iris, which opens again once the board has drawn.

The iris is the comic page's own way out of a panel, the rim is the gold edge of the game's panels, and the dots
are the print's halftone, so the change of screen reads as turning to the next panel. It closes on the point the
camera flies to and opens again from it, so the eye stays on the island across the cut. The board loads while the
iris is shut, so the entrance hides the load instead of adding to it.

A chart that is not drawn, or is drawn still (offline mode, the lite renderer and reduced motion), has no flight:
the iris closes at once, and with reduced motion it is a short fade. Coming back from the battle, the chart starts
over the battle's island and eases back out.

## Deck

`DeckScreen.razor` is the selected hero's loadout: what the hero brings to every battle, and the upgrades of its
cards. It follows deck builders such as Clash Royale and Marvel Snap, where the deck has a fixed size and a card goes in
by trading places with one already there, and perk loadouts such as Dead by Daylight's for the Deeds.

Two tabs in the header split the screen into pages, so the cards and the Deeds are never managed at once.

- **The Deck page.** Along the top, the cards of the deck in a row of slots. The deck's profile counts its cards
  by the kinds of step they have (move, attack, heal, shield, draw), so a trade shows what it changes. Below it the
  tray holds the hero's other cards, those it can use first and the locked ones drained and tagged with their level.
- **The Deeds page.** Along the top, a large socket for each Deed slot the hero has, with each Deed's text in full and
  the next slot to open shown locked and tagged with its level. Below them, the Deeds not equipped. The tab says how
  many slots are filled, and has a dot while a slot is free and a Deed could fill it.
- **The inspector.** On the Deck page, beside the cards, the card picked last at its largest, with its upgrade path: the
  base card on top and a column for each fork, the tiers going down. The version owned is gold, the next upgrades have a
  gold rim, and the other side of a fork already taken is struck out. A press on a step shows it in full, and on the
  next upgrade shows its price, Buy and Test drive. On a narrow window it opens over the screen when a card is picked.

A card dragged onto another trades places with it: a tray card takes the place in the deck of the card it is dropped on,
and two deck cards change places. A Deed dragged onto a socket fills it or trades with the Deed in it, and a Deed
dragged from a socket to the tray comes off. While something is lifted, every place it may go has a dashed gold outline,
and the one under it a solid, glowing one. The items glide to their new places. Every drag has presses that do the same,
for a finger that would rather tap and for the keyboard: the inspector's swap button asks which card to trade with, a
tray Deed's press fills a free socket or asks which Deed to replace, and a socket's × takes its Deed off. A card the
hero can upgrade now carries a green badge with a gold arrow, so the player finds it without opening each card. An
upgrade bought pops with a comic burst behind it, and the points and gold it cost pop as they drop.

## Battle

`BattleScreen.razor` states what is happening and does not explain how to play, and shows only what a turn needs.
The board shows down to the bottom edge: nothing draws a band across it, and the hand and the turn controls stand
over it. The top edge is left to the board too, apart from the menu button and the plaque of an enemy the player
inspects.

**The muster.** During the muster the screen shows both heroes and who has arrived, and nothing else
(`MusterPanel.razor`), with the muster's countdown as a clock under the title.

### The hand

The controlled hero's hand is held as a fan along the bottom (`HandFan.razor`), low enough that the lower part of
each card is below the screen's edge, as card games such as Slay the Spire and Hearthstone hold it. The names and
the first steps show, and the board keeps the rest of the screen. The card under the pointer, or raised by a tap,
straightens, rises wholly into view and grows so all its steps can be read. Cards the hero can play now are haloed
and the rest dimmed. The fan's shape is a pure function of the hand's size (`HandFanGeometry.cs`).

**On a phone** held sideways, where a browser's toolbars leave little height, the hand is a drawer, as in Hearthstone
on a phone: the cards are smaller and rest lower, with only their names and costs in view, and a tapped card rises to
nearly twice their size, so it reads whole over the board. The plaques are narrower and tighter, and keep all they
show. The board takes the rest. This is the battle's layout for any window under 500 px tall
([`../screen-layout.md`](../screen-layout.md#the-smallest-window) is how a phone's page is sized).

The hand moves as a held hand of cards does (`WebClient/scripts/hand-motion.ts`):

- **The fan is held in 3D.** Each card leans back a little and turns toward the middle of the hand. A raised card
  stands up on a spring and turns toward the pointer resting on it, with a glare that follows the pointer, and the
  cards beside it part to make room. A card that becomes playable catches a sheen a couple of times.
- **A dragged card** follows the pointer as a lifted copy that leans with its speed. It glows when letting go would
  play it, and flies back otherwise. A mouse click on a card that cannot be played shakes it.
- **Cards fly between the places they go.** A played card flies into play from where it was, turning as it flies, and
  lands with a slam and a comic burst behind it. A card leaving play
  flies to the discard or exhausted pile. A reshuffle sends card backs from the discard pile to the draw pile, and
  a drawn card flies in from the draw pile, turning face up.

The motion is the client's alone and follows what the screens show, so it never changes what is played. Reduced
motion keeps the drag and drops the rest.

### Around the hand

- **The card in play** stands under the plaques, larger than the hand's cards, with who plays it: this player's
  own, or else the one the board shows being played. It follows its steps as the board plays them: the step being
  resolved glows gold, and each step resolved is drained and stamped with a check.
- **The piles** of the controlled hero stand side by side at the bottom, left of the hand: the draw pile, the
  discard pile and the exhausted pile, each a symbol with its count, named in its tooltip. Their counts are quiet,
  so they do not draw the eye from the hand.
- **A banner over the hand** names the step being chosen, with Skip step, only while this player's hero has a step
  to choose. Otherwise it says more quietly what the battle waits for.
- **End turn** stands right of the hand in the bottom right corner, with the retreat above it while the retreat is
  switched on (it is off now: [`game-design.md`](game-design.md#retreat)). It stays on screen for the whole battle and
  is disabled while the player cannot end the turn, its title saying why. It glows once no hero of the player has a
  card play left. The round is a sticker on it.
- **The turn's clock** is not shown until its last seconds (`RopeFuse`), when a rope just over the hand burns down
  toward End turn. Like a fuse, it warns without a number to read, and it moves smoothly because it is a CSS animation
  started as far in as the clock is.
- **The score and gold are not shown** while the battle runs. The tally gives the final score, its tier and the
  gold looted. A felled bandit's floating number names the gold it dropped with its score.

### The plaques

Each hero has a plaque in the left panel. It shows the hero's portrait and name, its health with its shield (health
lost leaves a pale chunk on the bar that drains after it), the
cards it may still play this turn as card symbols, Thessa's Momentum as chevrons, its Deeds, and its seat's
presence as a dot, green when the player is connected and red when not. A hero that is down has its plaque drained
of color.

- **What the hero is doing** is a sticker pasted over the plaque's edge, so a co-op partner sees it at a glance and
  the plaque keeps its size: playing a card, or its turn ended. The plaque of a hero this player does not play also
  says when that hero is still choosing, and shows its ended turn as a green Ready with a check, so the player sees
  whether the party waits for the partner. This player's own hero, while simply acting, has no sticker.
- **The partner's raised card** stands beside that seat's plaque, a small copy with an "Eyeing" badge, until it is
  lowered or played ([`pings-and-signals.md`](pings-and-signals.md)).
- **An enemy's plaque.** The board has no tooltips. A figure the player inspects is read from a plaque instead: a
  hero's own plaque comes forward with a rim, and an enemy gets a plaque of its own under the menu button, only
  while it is inspected, so the screen carries no enemy panels the rest of the time. It shows the enemy's picture,
  name and health, its Move and Attack as the cards' stickers, its Range as the cards' chip, and its initiative,
  which orders the enemy phase.

### Who is who

- **The controlled hero** is marked in two places. Its plaque has a gold rim and stands forward, and the player's
  other plaque is dimmed. On the board it is lifted, with a ring under its base and a gold arrow over its head,
  for the whole battle while it stands. The arrow is kept inside the part of the screen the panels leave showing,
  so a hero on the board's far edge still shows it.
- **A seat that is not this player's is named by its player**, not its hero: "Mira plays" over the card in play,
  "Waiting for Mira." over the hand. A seat the sidekick plays, the computer partner's or one whose player is gone,
  is "the sidekick". In a solo battle the player holds both seats, so the heroes are named.
- **A name tag on the board.** The hero of a seat that is not this player's carries a tag in its hero's color, with
  the same name, or "Sidekick". The tag follows its figure and takes no pointer, so the hexes under it still take
  clicks. A hero that pings says the ping's word in a speech balloon that stands in place of the tag for a few
  seconds ([`pings-and-signals.md`](pings-and-signals.md#what-the-players-see)).

### What the board adds

A step that resolves by itself, such as an area attack after a move, is named over its hero, above where damage and
heals float, and followed by a short pause before its effects play, so it does not run straight on from the step
before it. It is named even when it has no effect, such as an area attack with no enemy adjacent, so the player
sees that it resolved.

### A solo battle

The player holds both seats, and the screen shows and sends for the controlled one. The player switches heroes
with Tab, the plaques, or a click on a hero on the board. There is no separate switch control. When the player
switches, the hand shown slides down off the screen and the other hero's hand slides up. End turn ends the turn of
both heroes at once, so the screen does not move from one hero to the other as turns end. The one automatic switch
is for a controlled hero that is not acting while the other is, as when it is down.

## The post-battle tally

When the board has shown the battle's end, the tally (`BattleTallyView.razor`) covers it and plays once:

1. **The outcome.** The outcome and island arrive on a marble tag, and the tier slams in as display lettering.
2. **The score.** A marble ledger lists the kills and rounds with the battle's score (what the kills earned, less
   what downed heroes lost), what the party's health or a wipe did to it, and the final score, which counts up and
   then fills a track marked with the island's three thresholds.
3. **The heroes.** Each of the player's heroes, in a strip in its own color, takes its Renown: the chip drains into
   the level bar, and a level gained bursts behind the level badge. What the levels opened pops in under it:
   upgrade points, Deed slots and new Deeds, new cards and islands, a new upgrade tier, and the first upgrade the
   hero can now afford. Each strip's purse counts the party's loot into that hero's gold at the same time.

Skip jumps to the end, and Return home is there from the start. Every part holds its place from the start, hidden
until it arrives, so the window keeps its size and does not move while it plays. On a short screen, such as a
phone held sideways, the heroes stand beside the ledger.
