# Matchmaking

How players get into a match, and why a match is always full.

## The flow

1. **Play** puts the player in the **queue**: a single, server-wide list that the matchmaker holds. The server
   answers Play, so the client knows whether the player was queued or refused, and how long they wait at most.
2. The matchmaker forms a match when:
   - **A full table is waiting.** The match forms at once.
   - **The longest-waiting player has waited the fill wait.** The match forms with whoever is waiting.
   - **Any queued player presses "Start now".** That player is always among the seated ones.
3. **CPU nations fill every empty seat.** A lone player who presses Play gets a full match within the fill
   wait, or at once with "Start now".
4. The matchmaker creates the match and tells each human player's server their seat. The player's server moves
   the player into the match, or leaves the seat to the CPU.
5. **"Leave queue"** takes a queued player back to the menu.

## Rules

- **A match always has a full table.** Ganging up, being the obvious leader and stray fire only work with
  several rivals. Padding with CPU nations keeps that true at any player count.
- **The queue always produces a match.** Nobody waits longer than the fill wait for others to arrive.
- **The wait counts from the longest-waiting player.** A player who joins a queue gets a match when the
  longest-waiting player's fill wait runs out. A player left behind by a full table keeps the time they have
  already waited.
- **Players do not see the queue.** No client is told who is waiting or how many. The match-finding dialog
  shows only the longest the player still waits.
- **Going offline leaves the queue**, so no match forms around someone who is not there. A seat is also
  left to the CPU when the player's client is not connected, because a session outlives a closed tab for a while.
- **A player whose match cannot be set up keeps their turn.** The matchmaker puts them back at the front of
  the queue with the time they first joined, unless they left meanwhile.
- **A player whose server never got their seat is not queued again.** The CPU plays their nation, and their own
  search timeout returns them to the menu.
- **A search never waits forever.** The queue is in the matchmaker's memory, so a matchmaker that restarts
  has forgotten everyone. Each player's server ends a search that got no match within the search timeout
  and tells the client, which returns to the menu.
- **A match that refuses a player is forgotten.** A player whose match is gone, or no longer seats them, is
  not locked out. The next login starts on the menu.
- **Leaving the queue wins over a seat still on its way.** The player's server actor takes a seat only if
  the player is still searching. A player who left the queue, or whose session ended, after being picked is
  not pulled into the match. The CPU plays their nation instead, so the table stays full. The actor handles
  one message at a time, so a cancel and a seat cannot both win.
- **Queueing does not carry over to a new session, but being in a match does.** A player who was only queued
  comes back to the menu, because matchmaking is always a deliberate choice. A player who was in a match
  comes back into it, because a match keeps running for a round after its last player leaves.
- **An ended round is not rejoined.** The players keep the result on screen until they leave, and the match
  shuts down when the last of them has. A player who comes back in a new session after the round ended starts
  on the menu.
- **Offline mode has no matchmaking.** The matchmaker and the matches live on the server, so Play is disabled
  offline.

## Timing

- **The client counts down a duration, not a time.** It counts down the longest wait from when the server's
  answer to Play arrived, so its device clock does not have to agree with the server's. A match forms sooner
  when others were already waiting or the table fills.
- **The matchmaker acts when something changes:** a player joins or leaves the queue, presses "Start now",
  or the fill wait of the longest-waiting player runs out. For the last it schedules one wake-up, and
  schedules it again whenever players remain after a match forms.
- **The fill wait is a runtime option** (`Matchmaking:FillWait`), read at server start. The player actor's
  search timeout (`MatchmakingOptions.SearchTimeout`) is derived from it, so it always outlasts the fill wait plus
  the time a match takes to form. It cannot change while the server runs, because a search in progress has
  already scheduled its timeout from the old value.

## Why the matchmaker has no model

The matchmaker is a plain entity actor, not a multiplayer entity. Clients do not subscribe to it, it has no
shared model and it does not tick. That costs one in-memory ticket per waiting player, and nothing is sent
to the other waiting players when someone joins or leaves. The match is the multiplayer entity: every
participant runs its model in step with the server (see [`match.md`](match.md)).

## Code

- `SharedCode/Matchmaking/` — the client's requests, the server's answers, and `MatchmakingRequestState`, which
  every client (through `ClientCore`) and the bots share to track their requests and what the menu and the match-finding dialog
  allow.
- `Backend/Server/Matchmaking/` — the matchmaker actor (`MatchmakerActor`), the queue (`MatchmakingQueue`), the
  matchmaking decisions (`MatchmakingPolicy`, both unit-tested), the timings (`MatchmakingOptions`) and the
  messages between the matchmaker, the player actors and the matches.
- `Backend/Server/Player/` — a player's search, leaving the queue, taking a seat and return to a match.
  What the player actor does when a match refuses the session is in `PlayerMatchmaking`, unit-tested.
