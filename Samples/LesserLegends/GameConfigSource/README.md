# Game config sources

Every designer-tunable value in the game, one CSV file per game config entry. The build reads them into a config
archive. [`docs/design/game-config.md`](../docs/design/game-config.md) says why the config is structured this way,
what the build validates, and how an archive is published.

```bash
dotnet run --project tools/GameConfigGen                            # build both archives

# Build a variant somewhere else, a what-if, without touching the committed archives. A relative path is taken from
# the folder of metaplay-project.yaml, wherever the command was run from.
dotnet run --project tools/GameConfigGen \
    -- --sources /tmp/experiment --static /tmp/static.mpa --shared /tmp/shared.mpa
```

## The files

The file name is the entry name declared in `SharedCode/GameConfigs/SharedGameConfig.cs`: the build asks its
source for one sheet per declared entry. **Adding an entry means adding its sheet**, or the build fails, and the
build tool names the missing file.

Each sheet's columns are the members of its config class in `SharedCode/GameConfigs/`, and the `//` rows
of a sheet that has them say what its groups hold. The rules that use these values are in
[`battle-rules.md`](../docs/design/battle-rules.md) and [`player-progression.md`](../docs/design/player-progression.md).

## Cards

**Steps.** A card has no cost: a hero plays up to `CardsPerTurn` (`Global.csv`) cards a turn. The `Steps` column
lists what the card does, as steps separated by `;`. A step is an op, a whole amount of 1 or more, and options in
any order.

| Op | Effect | Options |
|---|---|---|
| `move N` | Move up to N move points. | `jump`: ignore terrain, figures and water cost on the way. |
| `attack N` | Attack with strength N. | `range N`: reach in hexes, default 1 and at least 1. `targets N`: how many different enemies it may hit, default 1 and at least 1. `push N`: hexes a surviving target is pushed in a straight line, default 0. `area`: hit every adjacent enemy, with no pick. |
| `heal N` | Heal N. | `range N`: reach in hexes, default 1. `range 0` reaches only the hero itself. |
| `draw N` | Draw N cards. | None. |
| `shield N` | Gain N shield, which absorbs enemy damage until the next round. | None. |

Move, attack and heal wait for the player to pick a hex or a figure, except an `area` attack. Draw, shield and an
area attack resolve on their own.

For example, `move 4; attack 2` is a move of 4 followed by an attack of 2, `attack 2 range 3 targets 2 push 1` is
one ranged attack, and `move 4 jump; draw 1` jumps and then draws a card. A cell that does not parse fails the
build with the card, the column and the reason. The step vocabulary is closed, so a new card is a sheet row and
never a code change.

**Upgrades.** A row with a `Base` is an upgrade of that base card. `Requires` names the version it replaces, the
base card or an earlier upgrade, and `Tier` is one more than that version's tier. Two upgrades that require the
same version are the two branches of a fork: buying one rules out the other. An upgrade costs its `Gold` and its
`Points` from the hero, and keeps its base card's `Hero`, `Wind` and `Exhaust`. A base card leaves `Base`, `Requires`,
`Tier`, `Gold` and `Points` empty.

**Exhaust.** Write `true` in `Exhaust` for a card that leaves the battle once played.

## Islands

`Islands.csv` is a multi-row sheet: the key row and the rows under it form one island.

**The map.** `Rows[]` holds one string per hex row, top to bottom, one character per hex. Rows are offset: odd
rows sit half a hex to the right, so row r's first column is at axial `q = −floor(r / 2)`.

| Character | Hex |
|---|---|
| `_` | No hex. |
| `.` | Floor. |
| `#` | Ruin. Blocks movement and sight. |
| `T` | Olive trees. Block movement and sight. |
| `~` | Shallow water. Costs more to enter. |
| `1`, `2` | The start hex of seat 0 and seat 1. Floor. |
| `a` to `z` | A spawn point with that name. Floor. |

**The waves.** `Waves[]` holds one cell per round, at least as many as `RoundCap` (`Global.csv`). A cell lists the
enemies that arrive at the start of that round as `enemy@spawnpoint`, separated by spaces, for example
`guard@a slinger@b`. An empty cell is a round with no wave. What terrain and a taken spawn point do in a battle is in
[`battle-rules.md`](../docs/design/battle-rules.md#movement).

## How a sheet is written

- **The header row names members.** A column header is the member name, exactly and case-sensitively:
  `displayname` does not match `DisplayName`. An unknown header fails the build, unless every cell under it is
  empty, in which case the column is silently dropped. So a misspelled column that nobody has filled in yet passes.
- **One column carries the key**, tagged `#key`. A single-object entry such as `Global.csv` is the exception: it is
  written as `Member,Value` rows.
- **A blank cell means "not written here"**, which leaves the member at its C# default.
- **A multi-row item** leaves the key cell empty on its continuation rows, and ends at the next row that fills one. A
  collection member is written as a `Foo[]` column, one element per cell down the item's rows, or across the `Value`
  span in a `Member,Value` sheet. `Foo[N]` addresses one element, and a dotted header (`Schedule.Start.Date`) reaches a
  nested member. A `Foo[]` column does not by itself make an item multi-row.
- **`//` in a header cell drops the column, and `//` in the leftmost cell drops the row.** That is where a note to
  the next editor goes. The test is the raw cell value, untrimmed, so the `//` must be the first two characters.
  The `Cards`, `Deeds` and `Global` sheets start their groups with a `//` row.

## Before changing a row

**Ids are permanent**: a row can be retuned, never renamed. The rules for changing a published row are in
[`game-config.md`](../docs/design/game-config.md#structure-rules).
