# Game Design

What Lesser Legends is, as built. The rules in exact form are in [`battle-rules.md`](battle-rules.md). The numbers live
in the sheets in `GameConfigSource/`, and this doc names them instead of copying them. The longer-term design, with
multi-battle runs, is in [`roguelite-design.md`](roguelite-design.md).

## The pitch

Two heroes, each carrying a heroic title (an Epithet), fight the bandits of King Braggas on a small island. A battle
lasts a fixed number of rounds at most (`RoundCap`). Enemies arrive in waves, one wave per round, and the waves grow
until they are more than the party can clear. Every enemy felled adds to the party's score, and every hero who goes down
takes a share of it away. From a set round on, the party can retreat and keep its score, once the retreat is switched
back on ([Retreat](#retreat)). The question the game is built to make players ask each other is "one more round?".

Everything in a battle is open information. Both players see both hands, both piles and every enemy's numbers.
Attacks have no random part, and the enemies follow fixed rules, so the party can predict what each attack and
each enemy will do. The only chance is in which cards each hero draws.

## A battle

A battle has four phases.

1. **Muster.** The party gathers. Each player brings the deck saved in their account and the island they asked
   for, if any, so there is nothing to choose. When every player has arrived, the island is settled and round 1 begins.
2. **Party turn.** At the start of each round a new wave arrives and each hero draws back up to a full hand
   from a shuffled draw pile. Both players then play cards at the same time, up to `CardsPerTurn` cards for each
   hero, and each player ends their turn when done. Cards not played stay in the hand. During the party
   turn, a player can also call a retreat, when the retreat is on.
3. **Enemy phase.** When both heroes have ended their turns, the enemies act one after another in a fixed order.
4. **End.** The battle ends when the round cap is reached, when the party retreats, or when both heroes are down
   at the same moment (a wipe). The final score sets a named tier, and the tier pays Renown to every hero that fought.
   Each of them also takes the gold the party looted.

## Heroes and traits

There are two heroes, defined in `Heroes.csv`. Each has one trait, a rule only that hero has.

- **Thessa the Gatebreaker** has **Momentum**. Every move point she spends is stored, up to a cap, and added to
  her next attack. She is a melee fighter with more health.
- **Evadne of the Four Winds** has **Winds**. Each of her cards names a wind, and the wind adds a bonus to that
  card: North adds push, East adds move, South adds attack, West adds range and healing. She fights at range.

## Cards

A card is a short list of steps. Move, attack and heal steps put the hero on the board, with options such as
range, several targets, area, push or jump, and the player picks where each one lands. Draw and shield steps
resolve on their own, and so does an area attack, which hits every adjacent enemy. Cards are rows in `Cards.csv`,
so a new card needs no code.

The design leans on the board, not on card combos. Cards have no cost: a hero plays a fixed number of cards a turn,
whichever they are. Most cards pair a move with an attack or a heal, so the choice each turn is mostly which cards to
play, where to stand and whom to hit.

A push sends an enemy in a straight line away from the hero. An enemy pushed into a ruin, a tree, the edge of the
map or another figure takes damage for every hex it could not travel, and so does an enemy it was pushed into. So
where a hero attacks from matters as much as whom, and one hero can line an enemy up for the other.

Played cards go to the discard pile. When the draw pile runs out, the discard pile is shuffled back into it, so
every card comes around again.

Some cards **exhaust** when played. An exhausted card is gone for the rest of the battle, so these are the
strongest cards, kept for the moment that needs them.

## Deeds

A Deed is a small passive bonus a hero carries into every battle, such as stronger attacks, longer range, more move,
or less damage from every hit. Each hero has its own Deeds, named for the feats of its legend, and a few Deeds are
open to every hero. A hero unlocks its Deeds as it levels, and equips them in Deed slots, which levels open
(`Levels.csv`). The player chooses which unlocked Deeds fill the slots on the deck screen,
between battles. Each level a hero gains fills its free slots, so a player who never visits the deck screen still
gets the bonuses its levels open.

Deeds belong to the hero, not to cards or to a moment in battle, so that every Deed and what it does is in plain view
on the deck screen before the player commits to it, and a card carries only its own steps. The choice of Deeds is
part of a hero's build, like its deck, and it gives levels something to reach for besides cards. Deeds are rows in
`Deeds.csv`.

## Enemies

The enemy types are in `Enemies.csv`. Each has health, move, attack, range, an initiative that sets its
place in the enemy phase, and a score value. Each type asks something different of the party:

- **Bandit Guard.** Melee, with nothing special. It goes after the hero it can attack for the least movement, and
  on a tie the hero with less health. It walks as far as its move allows and attacks if it can.
- **Bandit Slinger.** Ranged, and acts early. It keeps its distance: it shoots from the hex within its move that
  is farthest from the heroes. A hero has to run it down, reach it from range, or break its line of sight.
- **Bandit Captain.** Tougher melee. Bandits standing next to him hit harder, so the party wants him felled first
  or his men pushed away from him.
- **King Braggas.** The boss. He hits every hero within his reach, which is longer than a melee attack, so the
  heroes cannot both stand close to him.

## Islands and waves

An island (`Islands.csv`) is a small hex map, a list of waves with one wave per round, and three score
thresholds. Maps have open ground, ruins and olive trees that block movement and sight, and shallow water
that costs extra to cross. The maps are small so that the heroes meet the first wave in round 1 or 2, and so that
a push usually has something to hit.

The waves grow every round. The first rounds bring a few enemies, which a party clears as they come. King Braggas
arrives before the round cap, and the last rounds bring more than a party can fell in a turn. Enemies left standing
pile up, so each round the party stays is more dangerous than the one before. Harder islands, such as the Court of
King Braggas, open at higher levels.

## Scoring and tiers

A felled enemy adds its score value, which is the same in every round. When a hero goes down, the party loses a
share of its current score. At the end, part of the score depends on how much health the party has left. A wipe
keeps only part of the score. So the score a party has banked is at risk in every round it stays, and the later
waves are both where most of the score is and where it is lost.

The final score is compared with the island's three thresholds. They name how the tale is remembered: a
**Footnote**, a **Song** or a **Legend**. A score below the first threshold reaches no tier. Each tier, and no tier,
pays a set amount of Renown (`Global.csv`).

## Retreat

The retreat is switched off for now (`BattleRules.RetreatEnabled`), while its design is reconsidered. A battle ends at
the round cap, on a wipe, or when the players leave. The rest of this section describes it when it is on.

From the party turn after `EarliestRetreatRound` rounds on, either player can call a retreat. The
partner agrees or vetoes, and the party has one veto per battle. A retreat keeps the score with the health share
applied, the same as reaching the round cap. The exact rules are in [`battle-rules.md`](battle-rules.md#retreat).

## Going down

A hero at 0 health is down for the rest of the round. The party loses part of its score at that moment. At the
start of the next round the hero comes back with part of its health on the nearest free hex. If both heroes are down at
the same moment, the battle ends as a wipe.

## Progression

Progress is kept per player and per hero.

- **Renown** is experience. Each battle pays Renown to the hero that fought it, by the tier the score reached. It is
  never spent.
- **Gold** is loot. Each enemy type drops a set amount when felled (`Enemies.csv`), and each hero that fought takes
  the party's whole loot at the end, as it takes the battle's Renown. A wipe keeps the same share of it as of the
  score. Gold belongs to the hero, and pays for that hero's upgrades only.
- **Level.** A hero's level follows from the total Renown ever earned with it (`Levels.csv`) and never goes down.
  Each level gained grants the hero upgrade points (`PointsPerLevel`). Level opens new cards, Deeds, Deed slots,
  upgrade tiers and islands.
- **Unlocks.** A hero starts with some of its cards and unlocks more as it levels (`Cards.csv`). The player picks
  which cards form the deck, as many as `DeckSize` (`Global.csv`). The deck is what the hero brings to every battle,
  shuffled into its draw pile, and the player changes it between battles, never at the start of one.
- **Upgrades and forks.** Some cards have upgrades. An upgrade costs the hero's upgrade points and gold
  (`Cards.csv`), so level gates how many a hero can own and good battles pay for them. An upgrade replaces the card
  with a stronger version. Where two upgrades replace the same version, the card forks, and buying one branch closes
  the other. Each higher tier needs a higher level. Each upgrade carries an archetype tag such as
  Striker or Control.
- **Test drive.** Before a battle, the player can pick one available upgrade they do not own. It replaces the
  card in their deck for that battle. After the battle, unless it was abandoned, that upgrade costs less gold for good
  (`TestDriveDiscountPercent`).

[`player-progression.md`](player-progression.md) describes the player model, and
[`screens.md`](screens.md#the-post-battle-tally) the tally that shows each hero's Renown, levels and gold after a
battle.

## Solo play and the sidekick

In a solo battle the player controls both heroes. Each hero uses its own deck and level and earns its own Renown
and upgrade points, and each takes the battle's gold. Both heroes act in the same party turn, and one End turn ends
both ([`screens.md`](screens.md#a-solo-battle)).

A player who asks for a partner gets the sidekick if nobody joins within a short wait (`Matchmaking:FillWait`). The
sidekick is a CPU policy that plays the other hero (`SharedCode/Battle/Sidekick.cs`). It reads only the public
battle state and sends the same intents a player sends, so it can do nothing a player could not. It is deliberately
simple: it attacks what is in reach, heals a hurt hero, or moves toward the enemy, and keeps Exhaust cards for a
crowd. It never calls or answers a retreat. The same policy covers a human's seat when the player disconnects for too
long or leaves, and finishes a turn that runs past its deadline.

## Open questions

- **The sidekick's deck.** The CPU sidekick plays a fixed starting deck. The design calls for it to play the
  player's own progress with the other hero ([`matchmaking.md`](matchmaking.md#the-sidekick-seat)).
- **Two of the same hero.** Two players with the same hero can be paired. The design says the two heroes of a party
  must differ.
- **How hard the waves are for people.** The [balance readout](game-config.md#the-balance-readout) measures the
  sidekick pair, which plays far below a careful party. How hard the waves are for two people who plan together
  needs playtests.

## Deferred

These parts of [`roguelite-design.md`](roguelite-design.md) are not built:

- **Multi-battle runs:** the Chart, the Port, Provisions, Legend, Carriers, Burdens and the boss finale.
- **Boasts**, the optional goals of a battle.
- **Strain**, paying health for an extra hex, +1 attack or an extra card play.
- **Guild and friend features**, including the friend code. Partners come only from quick match.
- **Offline battles.** A battle always runs on the server.
- **Steering the sidekick with pings.** A ping marks a hex for the partner to see and has no other effect.
