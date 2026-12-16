# Battle Rules

The rules exactly as `SharedCode/Battle/BattleRules.cs`, `BattlePaths.cs` and `Hex.cs` implement them. Numbers
named in `code font` are members of `Global.csv` unless another sheet is named. Read the current values there.

The only random draws are the cards each hero draws and the island at the end of the muster, from the seed the host
draws for the action ([`battle-entity.md`](battle-entity.md#seeds-are-drawn-by-the-host)). Every list the rules walk is
in a fixed order (map rows, figure ids, a fixed order of the six neighbor directions), so two hosts always reach the
same result.

## Muster

- Nobody chooses anything during the muster. Each seat arrives with its deck, its hero's equipped Deeds and an island
  vote, which may be empty. A vote names an island whose `RequiredLevel` (`Islands.csv`) is at most the seat's hero
  level.
- When the battle is set up, each seat drops the island vote, cards and Deeds the battle's config does not have, and
  its test drive if its deck no longer holds that card. A seat whose hero the config does not have stops the battle
  from being made.
- The muster ends when every human seat has arrived, or when the muster deadline passes
  ([`battle-entity.md`](battle-entity.md#the-model-clock-and-deadlines)). A sidekick seat counts as arrived from the
  start.
- A player seated in another battle first declines this one (`BattleSeatDeclined`). The sidekick covers the declined
  seat, which no longer holds up the muster, and the player's account records no result from the battle. If no human
  seat has arrived and none is still awaited, the battle ends as `Abandoned`.
- If both seats voted, the island is one of the two votes, picked at random. If one seat voted, that vote is the
  island. If nobody voted, the island is drawn at random from the islands that every seat's level allows.
- Heroes start on the map's `1` and `2` hexes with full health. Each hero's draw pile is its whole deck, and its
  hand, discard pile and exhausted pile are empty. Each hero holds the Deeds its seat brought.
- Round 1 begins.

## Rounds

Each round is a party turn, in which both heroes act at the same time, and then an enemy phase. At the start of
each round, in this order:

1. The round number goes up. If it is now above `RoundCap`, the battle ends as `Completed`.
2. Every hero's count of cards played is set to 0, and its shield to 0.
3. Every hero who is down comes back if a hex is free (see [Downs and revive](#downs-and-revive)).
4. The round's wave spawns (see [Waves](#waves)).
5. Every hero standing draws until its hand holds `HandSize` cards (see [Drawing](#drawing)). A hero still down
   takes no part in the party turn.
6. The turn deadline is armed.

A battle does not end early when every enemy is felled.

## Drawing

Cards are drawn one at a time, each at random from the draw pile. When the draw pile is empty, the whole discard
pile is shuffled back into it first. With both empty, nothing more is drawn. A draw stops when the hand holds
`MaxHandSize` cards. The hand is kept from round to round: cards not played stay in it.

## The party turn

While a hero is acting it may play any card in its hand, until it has played `CardsPerTurn` cards this turn.
Playing a card takes it from the hand and counts as one of those plays, whether its steps are used or skipped. A
play not used when the turn ends is lost.

A card is a list of steps, resolved one at a time. A move step, a heal step and an attack step that is not an
area attack wait for the player to pick a hex or a figure. The player may skip the rest of any of those steps. The
other steps resolve on their own as soon as they are reached:

- **draw N** draws N cards.
- An **area attack** hits every enemy adjacent to the hero (see [Attacks](#attacks)).
- **shield N** gives the hero N shield. Shield absorbs damage from enemy attacks after `Armor`, and is lost at the
  start of the next round.

A hero has one card in play at a time. When the last step of a card is done or skipped, the card goes to the
discard pile, and the hero may play another card if it has a play left.

Both heroes act at the same time, each with its own card in play. A player ends the turn for every hero that
player plays that is still acting: one hero, or both when one player holds both seats. A player cannot end the
turn while any of those heroes has a card in play. The sidekick ends the turn of one hero at a
time. When both heroes have ended their turns and no retreat call is waiting, the enemy phase starts.

**Exhaust.** A card with `Exhaust` (`Cards.csv`) goes to the exhausted pile instead of the discard pile, out of the
battle, whether its steps were used or skipped.

## The enemy phase

The living enemies act one after another, lower `Init` (`Enemies.csv`) first, and on equal `Init` the lower figure
id first, so older enemies act before newer ones (see [Enemy behavior](#enemy-behavior)). Then the next round
begins.

## The effective step

What a step does is its printed numbers plus bonuses:

- **Deeds** the hero holds: `AttackBonus` on every attack, `MoveBonus` on every move, `HealBonus` on every heal,
  `RangeBonus` on attacks with range above 1 and on heals with range above 0, `PushBonus` on attacks that already
  push (`Deeds.csv`).
- **Winds**, for a hero with the Winds trait, from the wind the card names: North adds 1 push to every attack on
  the card, including attacks with no push. East adds 1 move. South adds 1 attack. West adds 1 range (on the same
  steps a range Deed affects) and 1 healing.

Melee attacks (range 1) and self-heals (range 0) never gain range.

## Movement

A move step has a number of move points.

- A normal move cannot enter ruins (`#`) or trees (`T`), and cannot pass through an enemy. It can pass through
  the other hero. Entering water (`~`) costs 2 points, every other hex costs 1.
- A **jump** move costs 1 point per hex for every hex of the map, including ruins, trees, water and occupied
  hexes.
- Either way, the move must end on a floor or water hex that no other living figure stands on.
- The path taken is the cheapest one. Among paths of equal cost, the one found first in the search wins, and the
  search visits neighbors in a fixed order.

## Line of sight and reach

A figure **reaches** another if the hex distance is at most the range and there is line of sight. Two hexes see
each other if no ruin or tree lies on the straight line between their centers. The line is sampled at every hex
step in whole-number arithmetic, and each sample is rounded to a hex. Adjacent hexes always see each other.
Figures do not block sight.

## Attacks

An attack step can name living enemies the hero reaches that this step has not hit yet.

- An **area** attack hits every enemy adjacent to the hero, in figure order, as soon as the step is reached. The
  player picks nothing and cannot skip it. With no enemy adjacent it does nothing.
- An attack with **targets N** names up to N different enemies, one at a time. It ends after N hits, when no
  target is left, or when the player skips.

For each enemy hit:

1. Damage is the step's attack plus the hero's stored Momentum. Momentum is then set to 0, so on a multi-target
   or area attack only the first enemy hit gets it.
2. If the enemy reaches 0 health it is felled, which scores (see [Score](#score)) and triggers kill splash.
3. If the enemy survives, the push is applied.

## Push

A push of N moves the enemy up to N hexes in a straight line, one at a time. The line is the one of the six
directions that points most nearly from the hex the hero attacked from to the enemy. When two directions are
equally near, the first in the fixed direction order wins.

The push stops at the first hex the enemy cannot enter: a ruin, a tree, no hex, or a hex another living figure
stands on. A push that stops early is a collision. The pushed enemy takes `CollisionDamage` for each hex of the
push it did not travel. If an enemy stood in the way, that enemy takes the same damage. A hero in the way takes
none. An enemy felled by a collision scores, and causes no kill splash.

## Momentum

A hero with the Momentum trait stores the move points each move step costs, up to `MaxMomentum`. All of it is added
to the damage of the next enemy that hero hits, and is then spent. A hero who goes down loses its Momentum.

## Heals

A heal step can name the hero itself or the other hero, if that hero is alive and reached within the step's
range. A heal with range 0 reaches only the hero itself. Healing never raises health above the maximum.

## Deeds

A hero's Deeds apply to all of its steps for the whole battle. Besides the step bonuses above, two Deed members act
elsewhere:

- `Armor` lowers the damage of every enemy hit on the holder, never below 0.
- `KillSplash` deals that much damage to every enemy adjacent to an enemy the holder fells with an attack. A
  splash kill scores, but does not cause another splash.

Which Deeds a seat brings is decided outside the battle ([`player-progression.md`](player-progression.md#deeds)).

## Enemy behavior

On its turn an enemy:

1. Finds every hex it could walk to with unlimited move points, by the movement rules above. Enemies can pass
   through other enemies but not through heroes.
2. Among those hexes where it could stand, finds the one with the lowest walking cost from which it reaches a
   living hero with its `Range`. On equal cost it prefers the hero with less health. If that is equal too, the
   hex found first and the lower seat win.
3. Walks along the path towards that hex as far as its `Move` allows, and stops on the last hex of that stretch
   where it can stand.
4. Attacks that hero if it now reaches it. Damage is the enemy's attack minus the hero's `Armor`, never below 0.
   The hero's shield absorbs as much of that as it holds, and loses what it absorbed.

If no hero can be reached from anywhere, the enemy does not move. An enemy's attack and health are its `Attack`
and `Hp` from `Enemies.csv`.

Three members of `Enemies.csv` change this for an enemy type:

- **`Skirmish`.** In step 2 the enemy looks only at hexes within its `Move` from which it reaches a hero, and
  takes the one farthest from the nearest living hero. Among equally far hexes the one found first wins, and from
  that hex it attacks the hero with less health. If there is no such hex, it follows step 2 as written.
- **`Rally`.** An enemy's attack gains the highest `Rally` among the other living enemies next to it when it
  attacks.
- **`Cleave`.** In step 4 the enemy attacks every living hero it reaches, in seat order.

## Waves

The island's wave for round N lists enemies as `enemy@spawnpoint`. Each spawns on its spawn point. If that hex is
taken, it spawns on the nearest free floor or water hex, with the first in map order winning a tie. If no hex of
the map is free, that enemy does not spawn this round. Two figures never share a hex.

## Downs and revive

A hero at 0 health is down. It loses its Momentum, its `Downs` count goes up, and the party loses
`DownLossPercent` percent of its current score, rounded down. If no hero is left standing, the battle ends as
`Wiped`.

At the start of the next round a downed hero comes back at half its maximum health, rounded up, on the nearest
free hex to where it fell. If no hex of the map is free, the hero stays down for that round and tries again at the
start of the next one.

## Retreat

**Switched off.** `BattleRules.RetreatEnabled` is false, so no retreat can be called. The rules below apply when it
is switched back on.

- Either seat can call a retreat during the party turn when the round number is above `EarliestRetreatRound`,
  whether or not its hero is still acting.
- A seat whose call was vetoed cannot call again in the same round. It can call again from the next round on.
- If the partner's seat is bot-driven, one player holds both seats, or the party's single veto is spent, the call
  ends the battle as `Retreated` at once.
- Otherwise the call waits for the partner. While it waits, the enemy phase does not start even if both heroes
  have ended their turns. The caller can take the call back.
- The partner agrees, which ends the battle as `Retreated`, or vetoes, which spends the party's veto. There is one
  veto per battle, shared by both players.
- A call still waiting at the turn deadline goes through. So does a call waiting on a seat that becomes covered.
- The battle's round count is the number of rounds played. A battle that ends during a round's party turn, by a
  retreat or because everyone left, does not count that round.

## The turn deadline

When the turn deadline passes and no retreat call is waiting, the host plays out every hero still acting with the
sidekick policy: it finishes any card in play, plays the cards the policy picks, and ends the turn. How long the
deadline is comes from the host ([`battle-entity.md`](battle-entity.md#the-model-clock-and-deadlines)).

## Score

A felled enemy adds its `Score` (`Enemies.csv`) to the party's score. The value is the same in every round.

Final score, with integer division:

- `Completed` or `Retreated`:
  `score × ((100 − HealthScorePercent) × maxHp + HealthScorePercent × hp) / (100 × maxHp)`, where `maxHp` is both
  heroes' maximum health added together and `hp` is the health of the heroes standing at the end. A hero down
  when the battle ends counts 0.
- `Wiped`: `score × WipeKeepPercent / 100`.
- `Abandoned`: no score.

A battle that ends `Completed` or `Retreated` is won, and one that ends `Wiped` or `Abandoned` is lost
(`BattleOutcomes.IsWin`).

The final score reaches `Legend` at the island's `LegendScore`, `Song` at `SongScore`, and `Footnote` at
`FootnoteScore` (`Islands.csv`). Below that it reaches no tier. Renown paid is `RenownLegend`, `RenownSong`,
`RenownFootnote` or `RenownNoTier` (`Global.csv`).

Each felled enemy adds its `Gold` (`Enemies.csv`) to the party's loot. Gold paid to each hero that fought, both of a
solo player's heroes included, is the whole loot for `Completed` and `Retreated`, `loot × WipeKeepPercent / 100` for
`Wiped`, and none for `Abandoned`.
