# Lesser Legends — Roguelite Design

The long-term design: the run structure, the progression layers and the shape of a single fight.
[`visual-identity.md`](visual-identity.md) defines the world, the tone and the look.

**This is the target, not the game as built.** The game as built is one battle at a time, described in
[`game-design.md`](game-design.md). Its battle is designed so the run can be added around it without changing it.
Where the two docs differ, `game-design.md` describes the game.

## What is built

| Part of this design | In the built game |
|---|---|
| [The harvest structure](#the-harvest-structure): escalating waves, a round cap, the retreat call | Built as one battle. The retreat is switched off, and a kill scores the same in every round. |
| [Thresholds](#thresholds): Footnote, Song, Legend | Built as the battle's tiers, which pay Renown. There is no live thermometer: the score shows only in the tally. |
| [The counterweight to recklessness](#the-counterweight-to-recklessness) | Built: a down costs a share of the score, and health left scales it. The sizes differ from the ones here. |
| [Card evolution](#card-evolution) | Built as upgrades with forks and archetype tags, paid with upgrade points and gold, not Renown. No reforging. |
| [The run is a test drive](#the-run-is-a-test-drive) | Built for one battle: a test-driven upgrade costs less gold afterward. |
| [Deeds](#deeds) | Built differently: Deeds belong to the hero, unlock by level and are equipped between battles. |
| [Cards and hands](#cards-and-hands) | Not built. A hero draws from a shuffled pile and plays a fixed number of cards a turn. |
| [Multiplayer](#multiplayer) | Open information and attacks free of chance are built. The heroes act in one party turn, then the enemies: initiative is not interleaved. No plan mode, no contested rewards. |
| [The run](#the-run), [Burdens](#burdens), [Legend](#legend), [Boasts](#boasts-and-the-retelling), [Strain](#strain), [the boss](#the-boss) | Not built ([`game-design.md`](game-design.md#deferred)). |

Also not built from the single-battle design:

- **Choosing a party.** A friend code besides quick match. Both players pick an Epithet after they are matched,
  and the two must differ: picking before matching would split the queue by hero.
- **Difficulty tiers.** The party picks a tier. Higher tiers have worse waves and pay more Renown. Tiers absorb the
  growing deck power and let partners of different levels play together.
- **Island offers.** Three island cards are offered, each player has one veto, and the party picks one.
- **A sidekick that is the player's own.** The sidekick plays the player's other Epithet with that Epithet's own
  deck and upgrades, so leveling a second hero also improves solo play. The player steers it with the pings a human
  partner would get: go first, protect me, focus this target, stay back.

Three targets from this design apply to the built game:

- **Cadence.** The first six to eight battles each bring a level or an affordable upgrade. After that a change
  arrives every two or three battles, and the changes are larger.
- **A visible change.** The results screen should end with a visible change to the deck whenever the player can
  afford one.
- **Unlocks open play styles.** A newly unlocked card should open a new way to play the hero, not replace an old
  card with larger numbers.

## Design pillars

**Joint planning is the core fun.** Two people working out a fight together is what the game sells.
Every system either feeds that conversation or gets out of its way.

**Total information serves speed as much as fairness.** Guessing takes longer than knowing. Open
plans, telegraphed enemy intent, and attacks with no random part are what make a six-minute fight with
real planning possible at all.

**Pressure comes from rising challenge, never from draining resources.** Attrition makes the optimal
play "do less": hoard the good card, stay out of range, end at full health. Nothing in this design
rewards conserving.

**Everything spent converts into power.** A burned card becomes a legend. Spent health buys a round.
Resources leave, but they leave as something.

**The player authors the escalation.** Difficulty rises because the party did something spectacular,
not because a timer advanced.

## Two layers of progression

The Epithet persists. The person carrying it does not.

A player owns a roster of **Epithets**, not a roster of heroes. The mortal carrying a title is rolled
fresh each run and is genuinely expendable, exactly as the premise in `visual-identity.md` describes.
This makes permadeath thematically correct rather than punishing, gives every run a different person
inside a familiar title, and removes the co-op problem of two players arriving with mismatched
character power.

| Persists (per player, per Epithet)  | Run-scoped (wiped every run)            |
| ----------------------------------- | --------------------------------------- |
| Renown and Epithet level            | The Carrier: name, Knack, Failing       |
| Evolved core deck (10 cards)        | Cards played, discarded, and burned     |
| Unlocked in-run upgrade pool        | Deeds inscribed this run                |
| Burdens (max 3, dischargeable)      | Legend, Provisions                      |
| Carrier history and past Retellings | Health                                  |

The permanent layer widens **who you are**. The run owns **the power curve**.

Target ratio: the permanent arc moves your _starting_ power up roughly 60–70% from first run to fully
evolved, comparable to a Gloomhaven level 1 to level 9 spread. A single run takes you to roughly 3×
whatever you started at. The run is always the dominant sensation, and difficulty tiers absorb the
permanent creep so a veteran tier 5 is as tight as a newcomer tier 1.

## Out-of-run progression

### Card evolution

Each of an Epithet's ten core cards has an evolution tree, two or three branches deep. Renown advances
one card one step. Permanent per Epithet.

Every tier is a genuine power increase, and no branch is globally better, so there is no solved build.

Evolutions must be able to change **play style**, not just numbers. Thessa's Momentum should be able
to become three different characters:

- **Bulwark** — Momentum converts into shielding adjacent allies instead of damage.
- **Batter** — Momentum caps higher and spends into pushes and collision damage.
- **Doorway** — the Gate becomes a placed object on the board that allies move through.

Tag branches with their archetype so players can see the shape. Do not add a mechanical alignment
bonus; let the identity emerge from four or five aligned choices.

### The run is a test drive

Runs offer temporary versions of permanent evolutions. At run end you keep one.

You are offered a fork such as _Tolling Bell_ as a run-only upgrade at Labor 2, play three Labors with it, and at run
end one of your permanent options is to make it yours forever, discounted because you earned it.

This solves the worst problem in permanent progression, which is players choosing upgrades from
tooltips they do not understand. It also gives losing runs real value: you still learned the card and
still earn the pick. Untested options stay available at full cost. A nudge, not a cage.

### Pacing

| Purchase           | Renown cost | Effect on cadence               |
| ------------------ | ----------- | ------------------------------- |
| Tier 1 step        | ~1 run      | Something changes every session |
| Tier 2 step        | ~2 runs     | Larger, less often              |
| Tier 3 capstone    | ~4 runs     | The build-defining choices      |
| Test-driven option | 30% off     | Rewards learning by playing     |

The resulting shape: your first six to eight runs each change something. Runs ten through twenty-five
change something every two or three runs, but the changes are bigger. One Epithet stays interesting
for forty-plus runs without ever finishing.

Two things keep the tail alive. **Switching Epithets restarts the fast phase**, which is the reason a
roster exists. **Reforging** lets you pay to re-fork a maxed card down a different branch, so a
completed Thessa can be rebuilt from Batter into Doorway rather than being finished forever.

### Burdens

When a carrier dies, the Epithet gains a Burden: the unfinished trouble of everyone who held it
before. _The last carrier drowned, so your first Labor of each run is a water map._ _Owed a debt, so
you begin the run with one card already burned._

Cap at three. Each is discharged by completing a specific Labor. Make some genuinely mixed rather than
purely punitive, so inherited trouble is also inherited strength.

## The run

Five Labors, one Port at the midpoint, one boss. Roughly 55 minutes.

| Beat           | Count | Each    | Total   |
| -------------- | ----- | ------- | ------- |
| Carrier pick   | 1     | 2 min   | 2       |
| Loadout pick   | 6     | 1 min   | 6       |
| Labor          | 5     | 5 min   | 25      |
| Boss           | 1     | 9 min   | 9       |
| Reward + chart | 5     | 1.3 min | 6.5     |
| Port           | 1     | 3 min   | 3       |
| Run end        | 1     | 3 min   | 3       |
|                |       |         | **~55** |

### Pre-run

Each player picks an Epithet from their roster. No duplicates in a party, since one title has one
carrier, which forces the party to negotiate coverage.

Each player then draws three candidate **Carriers** and keeps one. A Carrier supplies a name, a
silhouette variant, one **Knack**, and one **Failing**. Some Knacks touch the deck ("one card begins
the run evolved a tier") for cheap start variance without homework.

The boss is revealed now, so the whole run can be built toward a known ending.

### The Chart

Not a Slay the Spire map. With six nodes, branching is meaningless, and node-type choices ("elite or
shop?") are economy decisions, which are solo. **The chart choice is a tactical choice about the next
fight.**

At each stop, two or three islands are offered as cards showing everything about the Labor:

> **The Drowned Colossus**
> Fell as many Braggarts as you can
> Braggart Slingers, escalating waves, one Slinger-Captain
> Open water, almost no cover
> Boast: finish with both heroes above half health
> Offers: 4 at _a legend_

Now both players have grounded opinions. _"Open water kills my pushes but your winds get full range
there."_ The outer loop generates the same conversation the combats do, instead of competing with it.

Show a dim view of what lies beyond each island, giving two-step route planning without needing fifty
nodes to do it. Harder islands post better offers, which folds the elite-node tension into the map.

### Between Labors

One screen, roughly 80 seconds. **Three offers, two players, each takes one, the third is lost.** Every
reward is a negotiation.

Offers are drawn from: an Epithet upgrade, a card added to your run deck, a run-only card upgrade,
healing, Provisions.

There are no shop or rest nodes. Recovery is one of the offers, so choosing to heal is choosing not to
get stronger. This is the compression that makes a 1.3-minute beat work.

### The Port

Exactly one, at the midpoint, three minutes. The only economy screen in the run. Spend accumulated
Provisions on recovering burned cards, healing, or discharging a Burden.

The Port is also where you can **let the story cool**: spend Renown to drop a Legend level and face an
easier back half at lower reward. That is a genuine party argument, which is what you want from your
only economy screen.

### Run end

The closing ritual, three minutes: read your **Retelling** as a story, collect Renown, make one
permanent fork and watch your deck change.

Ending every session with a visible, chosen change to your hero is worth more than the power it grants.

## A Labor

### The harvest structure

Not "kill all enemies", which has a boring tail and a dead endgame. Not a fixed turn limit either,
because a known clock gets solved.

**Enemies arrive in escalating waves. The party may call the retreat at the end of any round and keeps
everything felled. Every round they stay, the next wave is worse. Hard cap at six rounds.**

The commitment decision happens every single round, out loud, between two people. _"One more?"_ is the
sentence the whole game is built to produce.

Score scales superlinearly, so a round-5 kill is worth noticeably more than a round-2 kill. Realistic
fights land at three to six rounds, four to seven minutes.

### The counterweight to recklessness

Two mechanisms, both continuous rather than binary.

**Going down costs half your take.** A wipe on round 5 still beats a cautious exit on round 2, but
suiciding into the last wave is a bad trade. A downed hero returns the following round at 1 health,
never benched for the rest of the fight.

**Party health is a score multiplier, not a gate.** Six kills at 3 health scores worse than five at
full. This makes Strain a genuinely hard trade.

### Strain

Take 1 damage to add 1 to an attack, move an extra hex, or play a third card half this round. Always
available, always a live decision.

Health fully recovers at the start of every Labor, so there is no cross-Labor conservation. All health
tension lives inside the six minutes where it is fun, and a hero at 2 health has agency rather than
fear: they can spend it and maybe make the round.

### One grammar, many nouns

Same shape every Labor, so players learn one rule and then read boards. Different tactical demands each
time.

- **Fell** as many Braggarts as you can
- **Loot** the chests scattered across the board
- **Rescue** villagers, each one walked out scores
- **Demolish** the siege engines
- **Duel** one enormous target, scoring damage dealt before you leave

Score by enemy or objective value, and place the valuable ones in the dangerous positions, so the score
itself is a targeting puzzle rather than an invitation to farm the weak.

### Thresholds

Show a live thermometer with named tiers: **a footnote / a song / a legend.** _"We're one kill off a
song"_ is exactly the sentence you want in round 4.

The threshold reached determines how many offers appear on the between-Labors screen.

### The boss

The one binary fight. After five harvest Labors, a hard win condition reads as a genuine change of
gear, and everything accumulated cashes out against it.

Failed Labors never end a run early. They feed the boss. **Never end a co-op run before the boss**,
because killing a 60-minute evening at minute 35 is worse than any balance concern.

## In-run progression

### Deeds

Whether these burned-card Deeds come on top of the hero's Deeds ([`game-design.md`](game-design.md#deeds)) or
replace them is open until the run is built.

A card that exhausts is a trap the player is meant to avoid springing. Flip that.

**When you burn a card, you inscribe it into the Retelling and choose one of two permanent run-long
Deeds.** The card's identity survives as a passive.

- **Bronze Thunder** burns into _They Heard It In The Next Valley_ (+1 range on all your attacks) or
  _The Bell Cracked_ (enemies you kill deal 1 to everything adjacent).
- **Solar Lance** burns into _The Sun Answers Her_ (+1 to all your attacks) or _Burned Through_ (your
  attacks ignore line of sight).
- **Swing the Gate** burns into _She Does Not Yield_ (you cannot be pushed, and enemies pushed into you
  take 1) or _The Gate Stands Open_ (allies adjacent to you take 1 less damage).

Burning your best card in Labor 2 is now a power spike, not a wound. The cost is still real, since the
deck is permanently one card thinner for the run.

**One Deed per Labor.** Burn a second card and you get the card effect but no inscription. That paces
the run to six Deeds, which is also a legible arc: your run _is_ the list of six deeds.

Deeds should stay flavorful and directional rather than large. `+1 range on all attacks` is about the
right size.

### Legend

Score, Deeds, and Boasts raise the party's **Legend**. Higher Legend makes Deeds hit harder and offers
richer. It also means the retelling has spread, and the world responds: Braggas hires better help, waves
get worse, rival heroes take an interest.

This is escalation the party opts into. A cautious party escalates slowly and takes weaker rewards. A
party chasing every Boast plays a much harder, much stronger run. Both are viable, and the choice is
made out loud before every fight.

It also self-balances the score system: a great Labor makes the next Labor's waves worse, so success
never snowballs into a solved run.

Legend must be legible at a glance, as one number with a visible next threshold, on the same screen as
the Retelling. If players cannot tell what raising it just cost them, the opt-in becomes a trap.

### Boasts and the Retelling

The best joke in `visual-identity.md` is that public retellings exaggerate the party's victories before
the party has left town. Make it mechanical.

**One optional Boast per Labor**, shown before the fight. _Finish in three rounds. Neither hero drops
below half. Fell three enemies in a single round._ Achieving it adds a line to the Retelling and grants
a run-long modifier: _"They say the Braggarts broke before the third bell"_ means enemies now flee at
low health for the rest of the run.

This costs no session time because it happens during a fight you were already playing, it deepens the
loadout conversation, and it makes runs tellable. A run becomes "the one where we never caught breath",
not "the one where I took the +2 card".

Keep Boasts achievable in the flow of good play rather than puzzle-like, or they will blow the
six-minute target.

## Cards and hands

An Epithet has a deck of **ten core cards**, permanently evolving between runs.

**Before each Labor, after seeing the island card, each player picks five from their remaining deck.**
This is a 60-second party conversation before every fight, which is the joint planning you want, moved
to where it does not stall the fight. Five open cards each also keeps in-fight rounds fast: planning
time scales with hand size, and hand size is the main dial on analysis paralysis.

Within a Labor, played cards go to discard and are unavailable for the rest of that fight. **Catch
Breath** recovers discards at the cost of the round. Discards fully return between Labors.

**Only burned cards persist.** The deck shrinks by choice, never by accident, and shrinking is always
paid for with a Deed.

Run arithmetic: start at 10, burn 4–6, gain 2–3 from offers, arrive at the boss around 6–7 cards and
picking 5 of them. A real squeeze, never a death spiral.

## Multiplayer

**Open information, always, in both hot-seat and networked play.** Hidden hands convert planning into
guessing, which is both slower and less fun. This is the most load-bearing decision in the design.

Six structural requirements follow from it:

1. **Telegraph enemy intent exactly.** You cannot plan together against information you do not have.
2. **Interleave initiative.** Heroes and enemies resolve in one ordered list, not two phases. Without
   interleaving there is nothing to sequence and nothing to discuss.
3. **Keep attacks free of chance.** Damage is a joint calculation instead of a slot machine.
4. **Make a third of the upgrade pool cross-player.** Not "helps your ally" but "sets up something your
   ally pays off". Thessa pushes a guard, Evadne's north wind pushes it further into the rocks.
5. **Contest the rewards.** Three offers, two takers.
6. **Shared Provisions.** One pool, spent at the Port. Shared scarcity is where co-op negotiation lives.

The retreat call is a party decision, made together, every round. It is the richest multiplayer moment
in the design.

**The ambitious version** is a plan mode: tentatively lay out both players' cards, see the projected
round resolve against telegraphed intent, adjust, then commit. Enemy AI is deterministic and the pick
system is promise-based, so a dry run is architecturally reachable. If one ambitious thing gets built,
build that.

## Speed budget

Six fights in an hour means combats average five minutes. Three levers do most of the work.

**A small board.** At move 3–4 on a board of 100 hexes, closing distance eats two rounds before anything happens.
Target **45–55 hexes** so contact happens on round one.

**Five-card hands**, as above.

**A short animation budget.** Banners for enemy names and phase transitions take about 400 ms or do not block, and
a global speed multiplier defaults to fast, so time goes to decisions rather than waiting.

## Open risks

**Deed power creep inside one run.** Six Deeds plus five offers plus Legend scaling compounds hard. If
Deeds get much larger than `+1 range`, Labor 6 stops being a fight.

**The retreat round becomes rote.** If the answer is always "leave after round 4", the decision is dead.
Make the call depend on board state rather than the clock: varied wave composition, high-value targets
arriving late, a wounded hero changing the multiplier math. If a player can decide when to leave before
the fight starts, you built a timer, not a decision.

**Island cards carrying too much information.** Objective, enemies, terrain, offers, and Boast on one
card. If reading one takes 90 seconds the outer loop doubles. These are the most demanding UI in the
design, and the comic-cover language from `visual-identity.md` is the right fit.

**Plan mode inviting unlimited what-if iteration.** Design it to answer questions, not to host debates.

**System count per Labor.** Players track the harvest noun, the retreat call, a Boast, whether to burn a
card, and Strain. If playtests run long, **Boasts are the first thing to cut.**

**Vocabulary drift between layers.** In-run card upgrades and permanent evolutions must share identical
wording, art, and badges, differing only by a marker saying whether it is yours or borrowed. If
_Tolling_ looks like one thing during a run and another at the run-end screen, the test-drive loop
breaks.
