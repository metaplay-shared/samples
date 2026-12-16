# The Sea Chart

A live map of the game world that every client holds: each online player is a ship, and each running battle is
shown on its island. It makes the other players visible, so the game feels inhabited even though a battle has at
most two players. The chart fills the home screen, so it is the first thing a player sees.

Code: `SharedCode/SeaChart/` (the model), `Backend/Server/SeaChart/` (the host), and the `SeaChart*` and
`IslandWindow` files of the web client, with the 3D scene in `board/chart.ts`.

## What the chart shows

- **A ship per online player**: the player's name, selected hero and its level, and where the ship is: at the
  port, searching for a partner (with the time the queue gives up and brings the sidekick, and the island the search
  asks for, if any), or in a battle.
- **A battle per running battle**, once the muster has picked its island: the island, the party, and how it is
  going: the round, the score and the tier it has reached, the kills, which heroes are down, whether the boss is
  on the island, and whether the battle has ended and how: its outcome.
- **A pennant** on the ship of each player in a battle that ended with a tier, won or lost. It flies for a few minutes.

An ended battle stays on the chart for a short while, so clients can show how it ended, and then goes.

## One entity, held by every session

The chart is one multiplayer entity (`SeaChartActor`, entity kind `SeaChart`, a singleton service). The player
actor associates it with every session on client slot `ClientSlotGame.SeaChart`, so every client gets the chart's
snapshot when its session starts and every change after that. The chart is in memory only, like a battle.

The chart holds nothing of its own. The player accounts and the battles report to it:

- **A player account** reports its ship when what the ship shows changes: when the session starts, when the player
  starts, cancels or ends a search, is seated in a battle or leaves one, and when the selected hero or its level
  changes. Only an online player reports, so an account recording a late result does not put a ship on the chart.
- **A battle** reports after each change to it, but only when what the chart shows of it has changed.
- **A ship leaves** when its player's session leaves the chart. The player sends nothing for it. A session is kept
  for a while after its client's connection closes, so the client may resume it. The chart's host hears
  when a session's client is away. When it has been for `SeaChart:ClientAwayWait`, the chart shows no ship until a
  client is connected again. A ship that comes back this way has lost its pennant.

## Few, small messages

One chart serves every player, so its traffic is kept small:

- **Reports are sent on change only.** Each is a one-way message. There are no requests, no replies, and no
  periodic reports.
- **The host batches.** It gathers reports and applies them at most once per `SeaChart:FlushInterval`
  as one `SeaChartApplyChanges` action, which the SDK sends to every client in one update. A ship or battle
  reported several times in that time is sent once, as its newest report. A session that starts makes the host
  apply what it has gathered at once, so the arriving client finds its own ship.
- **An update carries only what changed**: ships that are new or show something new, ships that left, battles the
  chart has not shown before with their party, and for a known battle only its progress. A report that says what
  the chart already shows is dropped.
- **The clock removes what time decides.** An ended battle after its linger, a pennant after its time, and a
  battle that has stopped reporting after a maximum silence are removed by the model's tick, which every copy of the
  chart runs at the same moment. That costs no message. The host sends its clock to the clients only every few
  seconds when nothing else changes.

A client counts down to a time on the chart, such as a ship's search end, with the chart's own clock
(`SeaChartService.Now`), which follows the chart's ticks. The device's clock only measures the time since the
last tick.

## Losing the chart

The chart is a view and nothing depends on it. If its host is lost:

- Each session closes its chart channel and plays on without the chart. The client's `SeaChartService` has no
  model until the player's next session.
- A new host starts empty when the next report arrives. Each battle returns with its next report, which always
  carries the whole battle, and each ship returns when its player's next session starts. A
  player who is still online and starts a search is shown until `SeaChart:SessionWait` runs out.
- A session whose chart refuses it goes on without the chart.

A ship reported by a player whose session never reaches the chart, as when the session start was refused, is
removed after `SeaChart:SessionWait`.

The host also stops itself when a new game config is published. It runs with the config that was active when it
started, and a session that holds it gets that config too, so an old host would make every new session download the
old config as well. Shortly after the publish the host stops, the sessions that held it lose the chart as above,
and the new host runs with the new config.

## The scalability limit

The single chart is a known bottleneck. Every update goes to every online client, so the host's work per update
grows with the number of players online, and each client receives every ship. The batching keeps this workable
for some hundreds of players online. A game with more players would split them over several charts, for example
charts of about 50 ships each, with each player shown on one of them.

## The view

The home screen draws the chart in 3D behind its panel: the port with a ship for each online player, the islands,
and a banner on its island for each running battle. The chart is framed in the part of the screen the panel leaves
free. The scene itself draws no text. The client draws the names, the badges and the flare over it in plain DOM.

### What stands on the chart

- **Names.** Each ship carries its player's name. The player's own says You, in gold. Each island has one name plate
  standing on its near shore, a marble plaque with an arrow, so the islands read as things to press. A round seal stands
  out of the plate's left end with the hero level the island needs. Where the selected hero's level is below it, the
  seal is ink with a padlock. The plate is a button that opens the island's window, as a click on the island does. Under
  the pointer it turns gold and lifts, and nothing on it scales.
- **Fewer names when crowded.** With hundreds of ships the names would cover the sea, so only some are shown: the
  player's own ship and battle always, then the islands' name plates, then battles, then other ships, each left out
  where it would overlap a name already placed. A name already shown keeps its place ahead of new ones, so names do not
  flicker as ships move. Another player's ship sailing between places has no name.
- **Sailing.** A ship in port keeps to its fairway and leaves past the breakwater's end. On open water it sails
  around any island in its way, never across one. A ship sent somewhere else while under way is routed from where it
  is, by the same rules, so it crosses no breakwater whenever its orders change. The water between the breakwater and
  the island east of the port is too narrow to sail: no battle anchors there, no ship waits there, and a ship rounds
  that island on its seaward side.
- **A battle's start.** A player is in a battle from the moment the search finds it, but the chart shows the battle
  only once its muster has picked the island. Until then the ship stays where it was bound, in port or at its waiting
  place, and then sails straight to the battle.
- **Battle badges.** Each battle's banner carries a round badge with one symbol and no words: crossed swords while the
  battle runs, a crown while King Braggas is on its island, and once it has ended a star in its tier's color (marble for
  a win with no tier) where it was won, or a flag where it was lost. The round, the score and the party are in the
  island's window.
- **A waiting ship.** A ship that searches for a partner on one island lies off that island, with its lantern and
  the ring that runs out with its wait. One that asked for any island waits outside the port.

### Battles come and go with ceremony

Each change to a battle is a comic beat, sized on the screen so it reads at the chart's usual zoom, and each looks
different from the others:

- **It breaks out.** A jagged red and gold impact pops over the island, a shock ring runs out across the water,
  and the banner's pole shoots up and its cloth snaps open. The banner holds a moment before the battle's life
  starts.
- **It runs.** The banner whips in the wind and small comic clashes pop beside it now and then, each battle on a
  beat of its own so the chart's battles do not pulse in step.
- **It ends, and shows how it went.** The battle reports how it ended, won or lost
  ([rules](battle-rules.md#score)). A won battle hoists its banner high and spins it round, with a star burst in the
  tier's color and confetti, both in the cream of a banner with no tier when it won none. A lost one's pole leans,
  its cloth droops, drained of color, and a dark cloud of smoke rises.
- **It leaves.** The banner hops and sinks out of sight, a lost one still drooping.

Battles already running when the chart opens stand from the start, without breaking out. A still chart shows only
the states, so a lost battle's banner simply hangs.

### The island's window

Only islands are picked. A click on the chart picks an island, even where a ship or a battle lies over it, and
opens the island's window. Ships and battles are not picked: what they are doing is in the window of their island.

The window is a dialog over a dimmed home screen with what a player needs to pick the island. It follows the
chart while it is open, and is part of the home screen, not of the chart:

- **The island:** its name, the level that opens it and what it is. The island's map and its tiers are left to the
  battle.
- **The foes** its waves bring, as their standees and names only. A mouse pointing at one, or a press on it, shows
  a popover with its stats and what sets it apart, so the window stays short. A tap or click anywhere else in the
  window closes the popover, but a swipe that scrolls the window does not.
- **Ongoing battles:** one list. First the battles that wait for a second player: each player who waits at the
  island, the player's own wait among them, with their hero, level and how long they have left. Then the battles
  under way, each one's party, round, score and tier so far.

**Playing an island.** The window's foot is two buttons side by side, with no other text:

- **Play with others**, the larger, in gold. It joins the player the queue pairs with first, or waits at the island
  for one, and if nobody comes in time the partner hero joins as a sidekick the computer plays. The queue pairs a
  search with the player who has waited longest at any island ([matchmaking](matchmaking.md#the-island-is-the-lobby)),
  so when that player waits at this island, their row has a Join button, which does the same as Play with others.
- **Play solo:** the player plays both heroes, and nobody waits.

Either asks for this island for this battle only. The window is the only way to choose an island and to play solo:
the panel's Play always looks for a partner on any island. An island the selected hero's level does not open is
barred: a veil of ink hatching lies over the whole window but its name, with a red stamp across its middle that says
Locked and the level that opens it, and both buttons are disabled. The veil takes no room, comes and goes with the
window, and catches the pointer, so nothing under it reacts.

### The flare

While the player is in port and another player waits for a partner, a speech balloon stands over the island they
wait at, its tail pointing down at the place off the island where their ship lies. It says who is looking for a
partner, with a Join button. For a player who asked for any island it stands over their place outside the port.

- It stands there from the moment it appears, while the ship still sails in under it, so the notice is seen where
  the waiting happens and Join holds still under the pointer.
- It names the player in place of the ship's own label, and needs no island name, which only a screen reader is
  told.
- It follows the place as the camera moves, and stays clear of the player's own name and the islands' name plates
  where it can. A name it still covers is left out, but a name plate, an island's button, stays under it, so
  Join stays pressable. Where the place is out of view, or the chart is not drawn, it stands at the top of the chart
  instead.
- Join starts a search that asks for the island the other player waits at. The flare names the player who has
  waited longest, so the queue pairs the search with them, as for Play with others.
- It is hidden while the player searches.

### The camera follows the player's search

The search panel and the way into a battle are in [`screens.md`](screens.md#searching-for-a-partner). The chart's
part:

- **While the player searches,** the camera frames the player's ship and the island it waits at, or the moorings
  outside the port for any island.
- **When the search finds its partner,** the camera frames that battle's anchorage and the partner's ship as it
  sails in, with the partner's name shown like the player's own.
- **When the battle opens,** the camera flies in to its island. Coming back from a battle, the
  chart starts close over that battle's island and eases back out to its usual view.

The client knows of its own search ahead of the chart: it sends the scene the island the search asks for from the
press of Play, and the found battle and its party from the moment the battle attaches, so the camera does not wait
for the chart's next update.

### Drawing

The view sends the scene the chart's state when the chart or the player's own search changes, and
only a state that changed. A ship searching for a partner counts down on the chart, so while one
searches the state is built again as the seconds pass.

How the chart is built and shares the board's renderer is in [`3d-views.md`](3d-views.md#loading).

**A still chart.** A player who asks for reduced motion gets a still chart: no beats, no flight. Browser tests
leave the chart out unless they test it ([`../testing.md`](../testing.md#writing-a-browser-test)).

## Offline mode

Offline mode has no chart. The client service's `Chart` has no model there, and the home screen shows the islands
and the port on an empty sea.
