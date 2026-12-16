# Player Progression

What a player's account holds, how the player changes it, and how a battle result reaches it.

Code: `SharedCode/Player/PlayerModel.cs` and `PlayerActions.cs`, and `Backend/Server/Player/PlayerActor.cs`.

## The player model

`PlayerModel` is the persisted account. It keeps one `HeroProgress` per hero, created with the starting deck the
first time it is needed, the selected hero and its test drive, the battle pointer (`CurrentBattle`, server-only,
[`matchmaking.md`](matchmaking.md#the-battle-pointer)) and the newest finished battles (`History`, up to
`HistoryLength`). `PlayerLevel` is the highest level among the player's heroes.

A hero's level follows from its total Renown through `Levels.csv`, so it never goes down. The hero earns upgrade
points for each level it gains, however the Renown arrives, and gold from its battles' loot. Its equipped Deeds
start every battle it fights.

A deck names base cards, and upgrades are kept apart in `Versions`. So an upgrade carries over when the player
changes the deck, and the deck the battle receives is resolved when the player asks for a battle: every base card
becomes the version the player owns, and the test drive replaces its base card.

### Migrations

The schema version is set by `[SupportedSchemaVersions]` on `PlayerModel`. A change that stored players
cannot load as they are raises the version and adds a `[MigrationFromVersion]` method that brings an older player
up to date when it is loaded.

## Deeds

A Deed (`Deeds.csv`) names the hero that can equip it, or no hero for a Deed every hero can, and the level that
unlocks it (`UnlockLevel`). A hero's Deed slots are the `DeedSlots` of its level (`Levels.csv`).

**Filling slots.** A new hero, and a hero that is paid Renown, first drops equipped Deeds the current config no longer
lets it hold, then fills free slots one level at a time: at each level
reached, every free slot takes the most recently unlocked Deed the hero does not hold, in sheet order on a tie. A
slot the player emptied, or one that a config change opened below the hero's level, is filled at the next level
gained. Equipped Deeds are never replaced. A CPU partner
seated at a level gets the Deeds this would give a hero leveling from 1 to that level.

**Resolving.** When the player asks for a battle, the seat takes the equipped Deeds that the current config still
allows the hero, up to its slots, so a config change that retires a Deed or raises its level cannot put it in a
battle.

## Actions

The player's actions are in `PlayerActions.cs`. Each refuses a change the hero's level, upgrades or Deed slots do not
allow, so a client cannot do through a crafted action what the screens do not offer. Selecting a hero, or buying
the upgrade being test-driven, clears the test drive.

An upgrade is **available** when the version the player owns is the one the upgrade replaces (its `Requires`
column) and the hero's level is at least the upgrade's `RequiredLevel`. Two upgrades that replace the same
version are a fork. Buying one changes the owned version, so the other is no longer available.

An upgrade costs its `Points` and its `Gold` from the hero (`Cards.csv`). An upgrade the player has test-driven
(`TestDriven`) costs less gold, by `TestDriveDiscountPercent`, and its full points.

## Applying a battle result

When a battle ends, it offers its result to the account of each human seat
([`battle-entity.md`](battle-entity.md#result-delivery-and-acknowledgement)). The player actor handles the offer by:

1. Enqueueing `PlayerApplyBattleResult` with what the offer carries.
2. Clearing `CurrentBattle` if it points at this battle.
3. Persisting the account.
4. Replying, which tells the battle the result is recorded.

`PlayerApplyBattleResult` does this:

- It adds a `BattleRecord` to the front of `History`, with the hero's level before and after, and trims the
  history to `HistoryLength`.
- Unless the outcome is `Abandoned`, it adds the result's Renown to the hero's `TotalRenown` with the upgrade points
  of every level gained, adds the result's `Gold` to the hero's `Gold`, counts the battle, updates `BestScore`,
  adds the test-drive card to `TestDriven`, and clears the selected test drive if it is still the one that was
  played.
- It raises `PlayerLevel` to the hero's new level if that is higher.

The Renown goes to the hero the seat played, even if the player has since selected another hero. A player who holds
both seats, as in a solo battle, gets one result that names the other hero (`OtherHeroes`). That hero is paid the same
Renown and gold, and the one record also holds its level before and after.

The client hears about a recorded battle through `IPlayerModelClientListener.OnBattleRecorded`, which repaints the
screens.

## Idempotency

The battle offers a result again until the account replies, so the same result can arrive more than once. Before
doing anything, `PlayerApplyBattleResult` looks for the battle id in `History`. If it is there, the action changes
nothing. Because `History` keeps only the newest `HistoryLength` battles, this check covers a repeat that arrives
before that many newer battles are recorded. A battle stops offering its result long before the player could
finish that many other battles, so a repeat always finds its record.
