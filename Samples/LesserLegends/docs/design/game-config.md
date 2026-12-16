# Game Config and Over-the-Air Publishing

How the game's tunable data is organized, how a build checks it, how a changed value reaches a running game, and
how the sheets are tuned.

## Why this matters

**A value changed in a sheet and published reaches a running game with no client build and no server restart.**
The whole structure exists to keep that true. A number compiled into the client, or read from a file at startup,
looks the same in code review but cannot be changed for players who are already playing.

## Config is CSV in the repo

Values are written as CSV files in [`GameConfigSource/`](../../GameConfigSource/README.md) and built into the
archive by the SDK's spreadsheet pipeline. There is one file per config entry, named after the entry. That folder's
README says how a sheet, a card's steps and an island's map and waves are written.

Files in the repo, not a Google Sheets link, mean a clean checkout builds with no credentials and no external
service. CSV, not C#, is what a designer edits and what a spreadsheet program opens.

Two properties hold, and anything added has to keep both:

- **The values travel in the archive, not in a binary.** A running game gets these numbers by downloading a
  published archive.
- **Nothing game-specific parses whole sheets.** There is no custom `GameConfigBuild`. The SDK reads every
  declared entry from the file of the same name. Game code only parses the text inside a cell where a column has
  its own notation: a card's steps, and an island's map rows and waves.

Values with only one correct value stay in code. Pacing durations are not config either. They are server runtime
options, because how long a player may think is a server setting
([`battle-entity.md`](battle-entity.md#the-model-clock-and-deadlines)).

## Validation is a build failure

A content rule that does not hold stops the archive from being written. Two things make that true:

- A parse failure, such as a card step that does not parse, aborts the build.
- `SharedGameConfig.BuildTimeValidate` runs `ContentValidator`. The SDK's validators only report into the build
  report, so the build tool (`tools/GameConfigGen`) refuses to write an archive whose report has an error.

The checks are in `ContentValidator` (`SharedCode/GameConfigs/ContentValidator.cs`). A check belongs here when the
failure it catches would otherwise look like a working screen: an empty deck, a wave that names a missing spawn
point, a hero no new player can field.

## Structure rules

- **Ids are permanent.** Player state stores card ids (decks, owned versions, test drives), hero ids and island
  ids. A row can be retuned but not renamed. A renamed card leaves every deck that held it pointing at a card that no
  longer exists.
- **Meaning is code, amounts are config.** What a step op or a trait does is code. How much, how many and which
  one is config.
- **A published card is not changed under players who own it** without considering what they paid for. A
  changed upgrade changes what every owner plays.

## Both archives are committed

The server boots from `Backend/Server/GameConfig/StaticGameConfig.mpa`, and the web client carries
`SharedGameConfig.mpa` built in. One command writes both:

```bash
dotnet run --project tools/GameConfigGen
```

The archives are not byte-reproducible, because each build stamps its own version hash. `GameConfigBuildTests`
(`tools/GameConfigGen.Tests/`) compares the committed archives with a fresh build of the sheets item by item.
Without it, a sheet edited without a rebuild would leave every test green while the server loads a stale archive.

## The publish path

Building an archive and making it active are separate steps. The build tool writes files. Publishing is a
LiveOps Dashboard action, which has an authenticated operator, an audit trail, and a permission
(`api.game_config.edit`).

To try the whole path: raise `CardsPerTurn` in `Global.csv` to 3, build, upload the built
`StaticGameConfig.mpa` to the server's admin API (`POST /api/gameConfig?setAsActive=false`, with the file as an
`application/octet-stream` body), and publish it from the Dashboard. Battles
created after the publish let each hero play 3 cards a turn, with no client build and no restart.

## The balance readout

`Backend/SharedCode.Tests/Battle/SelfPlayTests.cs` plays whole battles with the sidekick policy in both seats. It
is a fuzzer (every intent the policy sends must be accepted, and every battle must end), a determinism check (the
same seed plays the same battle), and the balance readout the sheets are tuned against.

```bash
dotnet test Backend/SharedCode.Tests/SharedCode.Tests.csproj --filter "FullyQualifiedName~SelfPlayTests" --logger "console;verbosity=detailed"
```

`SidekickPair_SurvivesPastTheEarliestRetreat` plays a fixed number of battles on every island, one per seed, with
two heroes played by the sidekick policy, both with the starting deck and no upgrades, at a fixed hero level with
the Deeds a CPU partner of that level holds, and with no deadlines. Attacks have no random part, so the seed
changes only the cards each hero draws. The sidekick never retreats, so every battle runs to the round cap or a
wipe. It fails if the average rounds on any island is not above `EarliestRetreatRound`.

For each island it prints the averages of the outcome and what the party meets at the start of each round. One
figure needs explaining: the **best exit** is the highest score a retreat would have banked at the start of any round
that allows one, or the final score if that is higher. Where the best exit is well above the final score, staying to
the end costs score, which is what makes the retreat a decision.

The sidekick pair is the floor of what players do: it has unupgraded decks and never retreats. How hard the waves
are for two people who plan together is not measured here. Rerun the command after changing a sheet to see how
the change moved the floor.
