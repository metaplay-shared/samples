# The Match

The rules of one round of Megaton.

## Format

- **A full table of nations** every round (see [`matchmaking.md`](matchmaking.md)).
- **A nation is its cities.** Its population is split unevenly across them, so some cities are worth more
  than others. Every nation's population is public.
- **A short, timed round**, preceded by a **briefing** that shows who is who. Nothing can be fired
  during the briefing.

## The arsenal

Every nation has the same set of **warhead sizes**. A bigger warhead destroys more population and takes
longer to charge, so the choice is between small warheads that come back quickly and big ones that are
slow but decisive.

- **Every size charges on its own, all the time.** There is no build command and no resource to spend.
- **At most one of each size is ready at once.** A ready warhead waits until it is fired, and its size
  only starts charging again after that. Holding one back costs the charging time that size is not using.

Charging is automatic so that the player's decisions are about *what to fire, at whom, and when*, rather
than about queueing builds.

## Striking

1. The player picks a ready warhead and an enemy city.
2. The missile **flies for a fixed time**, whatever its size or distance, so the whole table sees it
   coming. It leaves from one of the attacker's surviving cities.
3. On **impact** it removes population from the target city, unless that city or its nation is already
   gone.
4. A city with no population left is **destroyed**. A nation with no cities left is **eliminated**, and its
   player can stay to spectate.

## Winning

- The round ends when **at most one nation** is left standing, or when **time runs out**.
- The winner is the surviving nation with the **most population**.
- If no nation survives, it is **mutual annihilation: everyone loses**.

## CPU nations

A CPU nation fires what it has ready, at irregular intervals, at a random city of a random surviving
enemy. It has its own kind of id, so it can never be mistaken for a player. The CPU logic runs inside the
match itself and is deterministic, so it plays out identically on the server and every client with nothing
extra to synchronize. It still differs from match to match.

**The CPU also plays a player's nation until the player joins the match.** A player joins during the briefing,
so they play their nation from the round's first moment. A player who never took
their seat, such as one who left the queue just as the match formed, never joins, and the CPU plays their nation
for the whole round. The match decides this by itself from who has joined, so no message has to arrive for it.

**A nation whose player leaves during the round stands idle.** Leave match takes the player out of the match for
good, and the CPU does not take the nation over. It launches nothing more, and it can still win on population.

## Authority

The server runs the authoritative match. A client can only ask to launch: the server decides who is
launching, so no one can fire on another nation's behalf, and it rejects launches the rules do not allow.
Every participant receives the whole match state, so nothing in a match is secret.

A missile's id is its launcher's seat and how many missiles that nation has launched. Each nation numbers
only its own missiles, so two nations never pick the same id, and a client knows the id of its own next
missile before the server confirms the launch.

## Code

- `SharedCode/Match/` — the rules, the launch action and the CPU logic.
- `Backend/Server/Match/` — creates a match's nations and runs the match on the server.
