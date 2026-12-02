# Game config sources

The CSV sheets the game config archives are built from, one file per entry declared in
`SharedCode/GameConfigs/SharedGameConfig.cs`. Adding an entry means adding its sheet, or the build fails. How to
write a sheet is in the starter project's
[`GameConfigSource/README.md`](https://github.com/metaplay-shared/blazor-starter-project/blob/main/GameConfigSource/README.md).

| File | Holds |
|---|---|
| `Global.csv` | Game-wide tunables. There are none: the match's tuning is in code (`SharedCode/Match/MatchModel.cs`). |

```bash
dotnet run --project tools/GameConfigGen                            # build both archives
dotnet run --project tools/GameConfigGen -- --dry-run               # build and validate, write nothing
dotnet run --project tools/GameConfigGen -- --print Backend/Server/GameConfig/StaticGameConfig.mpa
```

- **A validation error fails the build.** The command writes no archive and exits non-zero, naming the library, the
  row and the member. This includes errors from the SDK's item validators, which only report into the build report.
- **The archives are committed**: the server's, and each client's built-in copy of the shared archive (the web
  client's and the Unity client's). The tests in `tools/GameConfigGen.Tests/` fail if any no longer matches the
  sheets.
- **A rebuilt archive reaches players when the server restarts with it.** The server declares no config build
  source, so the LiveOps Dashboard cannot publish a new archive in this setup.
