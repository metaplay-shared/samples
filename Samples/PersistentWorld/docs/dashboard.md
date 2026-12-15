# The LiveOps Dashboard

The game has its own LiveOps Dashboard, [`Backend/Dashboard`](../Backend/Dashboard/). It is the SDK's dashboard with the game's
additions: pages for the worlds, and cards on a player's page for what the player owns and where it is. Each addition is a Vue
component registered through the SDK's integration API. The worlds pages and the release of a player's belongings are backed
by admin API controllers of the game's own, with their own permissions and audit log events, and the other cards read the
SDK's player data. This doc describes them, and how the dashboard is built and served.

## Building and serving it

The dashboard is a package in a pnpm workspace whose `pnpm-workspace.yaml` is at or above the project, built from source
against the SDK's frontend packages. Its entry point `src/main.ts` is the SDK's, and the game's additions are all registered in
[`src/gameSpecific.ts`](../Backend/Dashboard/src/gameSpecific.ts). `metaplay-project.yaml` points the CLI at it
(`features.dashboard.useCustom`, `rootDir: Backend/Dashboard`).

- **Locally,** a server serves the built dashboard from `Backend/Dashboard/dist` on its admin port, http://localhost:5550.
  A fresh checkout has no build. Without one, the server falls back to a prebuilt copy if it finds one: the game's own in
  `Backend/PrebuiltDashboard`, which doesn't follow the sources, or the SDK's, which has no worlds pages; otherwise to an
  error page. So run `pnpm install` once, then `metaplay build dashboard --skip-install`, and restart the server after a
  build. The build lags behind its sources until it is rebuilt.
- **In development,** `metaplay dev dashboard` serves it with hot reload on http://localhost:5551, which passes `/api`
  requests on to the server on port 5550 ([`vite.config.ts`](../Backend/Dashboard/vite.config.ts)).
- **In the cloud,** the server image's build builds the dashboard from source, installing its packages from the
  workspace's lockfile with `--frozen-lockfile`, so a new dependency's change to that lockfile is committed with it. If
  `Backend/PrebuiltDashboard` holds a build, the image build takes that as it is instead, so delete it before deploying
  a change to the sources.

`pnpm --dir Backend/Dashboard typecheck` and `lint` check it. The E2E harness installs its packages and builds it on every
run, with `metaplay build dashboard` ([`testing.md`](testing.md#the-e2e-harness)).

## The worlds pages

`gameSpecific.ts` adds two routes, both behind the `api.worlds.view` permission: `/worlds`, listed in the sidebar as
"Worlds" under the "Game" category, and `/worlds/:worldId` for one world. Their data types and polling are in
[`src/worlds.ts`](../Backend/Dashboard/src/worlds.ts), and the map's, the treasure's and the chat's in `map.ts`, `treasure.ts` and
`chat.ts`.

### The world list

[`WorldListView.vue`](../Backend/Dashboard/src/views/WorldListView.vue) lists every world, with its players against its limit,
its vacant allotments and when it was last saved. It polls `GET /api/worlds`.

The list is read from the worlds' database rows, not from the worlds themselves, with the same query as the players'
world list ([`worlds.md`](worlds.md#finding-a-world-the-world-list)): the worlds with the most vacant allotments, here
up to `WorldController.MaxListedWorlds`, with no paging. So listing worlds starts none of them, and the counts are as of
each world's last save.

**Create World** opens a form for an optional name and a map layout, or a random one
([`CreateWorldButton.vue`](../Backend/Dashboard/src/views/CreateWorldButton.vue)). Without a name, the world gets one
generated from the `WorldNames` sheet ([`content-and-config-updates.md`](content-and-config-updates.md)).

### A world's page

[`WorldDetailView.vue`](../Backend/Dashboard/src/views/WorldDetailView.vue) polls `GET /api/worlds/{id}`. Unlike the list, this
asks the world itself, which starts it if it isn't running. Every answer then keeps the world awake for a while
(`WorldController.PagePollKeepAwake`), longer than the time between polls, so an open page keeps its world running without
stopping and starting it again.

The page shows:

- **An overview:** the players online against the limit, the vacant allotments, the layout, and when the world was created
  and last saved. **Rename** is here.
- **The map** ([`WorldMapCard.vue`](../Backend/Dashboard/src/views/WorldMapCard.vue)), drawn from the layout and the world's
  details, which shows what is on a tile when it is clicked. "Where Treasure Can Be Buried" marks the layout's treasure tiles. These are
  server-only in the config, and the dashboard can show them because it reads the server's config.
- **The treasure** ([`WorldTreasureCard.vue`](../Backend/Dashboard/src/views/WorldTreasureCard.vue)): the buried treasure, or
  when the next one is due, with **Bury Now**, **Remove**, and **Set Interval** and **Clear Interval** for a burial interval of
  this world's own ([`treasure.md`](treasure.md)).
- **The chat** ([`WorldChatCard.vue`](../Backend/Dashboard/src/views/WorldChatCard.vue)): the messages the world keeps. Chat
  isn't saved, so the card says it holds nothing from before the world last started ([`chat.md`](chat.md)).
- **Players Present**, **Allotments**, and **the audit log** of this world.

**Rename** ([`RenameWorldButton.vue`](../Backend/Dashboard/src/views/RenameWorldButton.vue)) checks the name as the operator
types. The world renames itself with a world action (`WorldRename`), so the players in it see the new name at once, and saves
before it answers. So the row, and the world lists read from it, have the new name as soon as the request returns
([`worlds.md`](worlds.md)).

## The player cards

`gameSpecific.ts` adds four cards to the top of the first tab of a player's page (`Players/Details/Tab0`). Each reads the
player's model from the SDK's player subscription. A player's belongings are either at home, in `PlayerModel.Belongings`, or in a
world's custody while the player is in it ([`custody.md`](custody.md)). In the second case the world holds them, not the
player's model, so the cards show the player's mirror of them, `PlayerModel.Custody.BelongingsMirror`, which is as of the
world's last save.

| Card | Shows |
| --- | --- |
| **World** ([`PlayerWorldCard.vue`](../Backend/Dashboard/src/views/PlayerWorldCard.vue)) | Which world has the player's belongings, by the name it had as the player joined and its id, linked to its page, and when the mirror was last updated. "The player is not in a world" otherwise. |
| **Inventory** ([`PlayerInventoryCard.vue`](../Backend/Dashboard/src/views/PlayerInventoryCard.vue)) | Each item type and how many the player has in all. While the player is in a world, a count that is partly at home has an asterisk, whose tooltip says how it splits; that is what reached home during the visit, such as a development grant. |
| **Outfit** ([`PlayerOutfitCard.vue`](../Backend/Dashboard/src/views/PlayerOutfitCard.vue)) | Each clothing slot of the config, head to feet, and the garment worn there, or "Nothing". |
| **Allotments** ([`PlayerAllotmentsCard.vue`](../Backend/Dashboard/src/views/PlayerAllotmentsCard.vue)) | The allotments the player owns, from the player's own record, each linked to its world ([`allotments.md`](allotments.md)). |

The Inventory, Outfit and Allotments cards are read-only. An operator gives items with the SDK's in-game mail, which the
player claims at home. For that, `gameSpecific.ts` registers the game's reward, `RewardItems`
([`PlayerRewards.cs`](../SharedCode/Mail/PlayerRewards.cs)), and a decorator for `ItemTypeId`, so that the dashboard
shows a mail's items, and the item picker in the mail form, by icon and name rather than by id.

### Releasing a player's belongings

The World card's **Release** brings home the belongings of a player whose world's database row is gone, since that world can
never give them back. When the player's actor refuses a release, and what comes home, are in
[`custody.md`](custody.md#the-operators-release). The button calls `POST /api/players/{id}/custody/release`, which answers
409 with the reason when the actor refuses, and a release is written to the player's audit log as
`PlayerEventReleasedFromCustody`, with what came back.

## The admin API

The controllers are in [`Backend/Server/AdminApi/Controllers/`](../Backend/Server/AdminApi/Controllers/). All paths are under
`/api`.

| Endpoint | What it does | Permission | Audit event |
| --- | --- | --- | --- |
| `GET worlds` | The world list, from the rows | `api.worlds.view` | |
| `GET worlds/createRules` | The longest name and the config's layouts | `api.worlds.create` | |
| `POST worlds` | Creates a world, `{"name":…, "layoutId":…}`, both optional; 400 for an unknown layout | `api.worlds.create` | `WorldEventCreated` |
| `GET worlds/{id}` | What a world's page shows, asking the world | `api.worlds.view` | |
| `POST worlds/{id}/name` | Renames the world | `api.worlds.edit` | `WorldEventRenamed`, unless the name is unchanged |
| `POST worlds/{id}/validateName` | Checks a new name, changing nothing | `api.worlds.edit` | |
| `POST worlds/{id}/treasure/bury` | Buries a treasure now. An optional `{"near":{"x":…,"y":…}}` buries it on the marked tile nearest that one, which the tests use to bury one next to a player | `api.worlds.edit` | `WorldEventTreasureBuried` |
| `POST worlds/{id}/treasure/remove` | Removes the buried treasure without a trace, and schedules the next one | `api.worlds.edit` | `WorldEventTreasureRemoved` |
| `POST worlds/{id}/treasure/interval` | Sets the world's own burial interval, exact with no spread, from `TreasureConfigValidation.MinBurialInterval` to `MaxBurialInterval`, as a duration in the admin API's format (`d.hh:mm:ss.fffffff`, such as `0.00:02:00.0000000`), or clears it with `null` | `api.worlds.edit` | `WorldEventTreasureIntervalChanged` |
| `POST players/{id}/custody/release` | The operator's release | `api.players.release_custody` | `PlayerEventReleasedFromCustody` |
| `worlds/{id}/development/…`, `players/{id}/development/…` | Test hooks, refused where development features are off ([`testing.md`](testing.md#test-hooks)) | `api.worlds.development`, `api.players.development` | |

A world that doesn't exist gives 404 (`WorldControllerBase.RequireWorldAsync`). A treasure action that the world
refuses, such as removing a treasure when none is buried, gives 409 with the world's reason. A rename that the world
refuses gives 400 with the reason. Each endpoint has a usage line in its doc comment, and most a `curl` example.

The worlds' controller (`WorldController`) doesn't derive from the SDK's `MultiplayerEntityControllerBase`. The SDK's
base controller searches worlds by id and reads each one's saved state, where the game wants the same list, from the
same row summaries, that players see. The SDK's dashboard actions exist only for players, so the changes to a world are
endpoints of the game's own. The release is an endpoint rather than a player dashboard action, because it is the
player's actor that finds out whether the world still exists.

### Permissions

[`GamePermissions.cs`](../Backend/Server/AdminApi/GamePermissions.cs) declares the game's permissions, in a group of their own
("Game-specific permissions"). The roles are defaults, which a deployment can change with the `AdminApi:Permissions` runtime
option.

| Permission | Allows | Default roles |
| --- | --- | --- |
| `api.worlds.view` | The worlds pages | GameAdmin, GameViewer, CustomerSupportSenior, CustomerSupportAgent |
| `api.worlds.create` | Creating a world | GameAdmin |
| `api.worlds.edit` | Renaming a world, and the treasure's controls | GameAdmin |
| `api.players.release_custody` | The operator's release | GameAdmin, CustomerSupportSenior, CustomerSupportAgent |
| `api.worlds.development` | The world's test hooks | GameAdmin |
| `api.players.development` | The player's test hooks | GameAdmin |

In the dashboard, the worlds pages' navigation entries and each button name the permission they need, so the SDK can
disable, with a tooltip, what an operator's roles don't allow. The server checks the permission on every request either
way (`[RequirePermission]`).

### Audit log events

Every change an operator makes through the game's endpoints is in the audit log, apart from the test hooks. The game's
events have codes of their own, above the SDK's
([`GameAuditLogEventCodes.cs`](../Backend/Server/AdminApi/GameAuditLogEventCodes.cs)).

| Event | Target | Records |
| --- | --- | --- |
| `WorldEventCreated` | The world | Its name and layout |
| `WorldEventTreasureBuried` | The world | The treasure's id, and whether it was asked for near a tile; never where it is, since that is what players look for |
| `WorldEventTreasureRemoved` | The world | The treasure's id |
| `WorldEventTreasureIntervalChanged` | The world | The new interval, or none |
| `PlayerEventReleasedFromCustody` | The player | The world, the custody token and what came back |
| `WorldEventRenamed` | The world | The old and the new name |

The world events derive from `WorldEventPayloadBase` and are written with `WorldEventBuilder`, which targets the world's entity
id. A world's page lists its own events, and a player's page lists the release with the SDK's player events.

## Tests

The dashboard is tested from the game's E2E suite, through the admin API and in the browser, rather than by tests in its own
folder. Before testing it, the suite checks that the dashboard the server serves is this tree's build
(`WebClient.Tests/DashboardUnderTest.cs`).

`WorldsAdminApiTests` calls the admin API (`WebClient.Tests/AdminApi.cs`; a local server lets every request in as
`game-admin`, and a test takes another role with the `Metaplay-AssumedUserRoles` header), and `DashboardWorldsTests`
drives the dashboard in the browser. The dashboard's lists are list cards (the SDK's `MListCard`), which draw only the rows
near the view, so a test that looks for a row in a list that may be long, such as the world list, finds it with the card's
search first (`DashboardPage.SearchListCardAsync`).

The cards on a world's page have pairs of tests of their own, through the admin API and in the browser: the map
(`WorldMapAdminApiTests`, `DashboardWorldMapTests`), the treasure (`TreasureAdminApiTests`, `DashboardTreasureTests`) and
the chat (`WorldChatAdminApiTests`, `DashboardChatTests`), with the records of the details' parts and the treasure's
endpoints in `MapAdminApi.cs`, `TreasureAdminApi.cs` and `ChatAdminApi.cs`. Renaming a world has a pair too
(`WorldRenameAdminApiTests`, `DashboardWorldRenameTests`), and the action itself is unit-tested in `WorldRenameTests`. On a
player's page, `DashboardPlayerItemsTests` covers the Inventory and Outfit cards at home, `DashboardPlayerAllotmentsTests`
the Allotments card, and `CustodyTests` the World card and the Inventory and Outfit cards while the player is in a world. A
browser test with a player in the world opens the dashboard in a desktop-sized browser context of its own, next to the
player's phone-sized page, and saves a screenshot of the card under `screenshots/` in the test's work directory.

The E2E harness builds the dashboard on every run ([above](#building-and-serving-it)). Against a hand-started stack the
dashboard tests are skipped when there is no build, and test the build that is there otherwise.

## See also

- [`worlds.md`](worlds.md): the worlds that the worlds pages show and change.
- [`custody.md`](custody.md#the-operators-release): the release, and the mirror that the player cards show.
- [`treasure.md`](treasure.md#operators) and [`chat.md`](chat.md#operators): the treasure and chat cards.
