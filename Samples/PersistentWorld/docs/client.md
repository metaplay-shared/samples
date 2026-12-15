# The web client

The web client runs **entirely in the browser** as a Blazor WebAssembly app, laid out for a phone held upright. The
Metaplay game client (the connection, the `PlayerModel` and the world's model, actions) executes client-side and talks
to the game server over a WebSocket. `WebClient/` is the game's app, and `WebClientBase/` the game-independent part it
builds on, the Blazor starter project's, kept as it is.

The client needs Chromium 114, Safari 17 or Firefox 125 or later. If you wrap it with Capacitor, set
`android.minWebViewVersion` to 114, since the default is 60.

## The `net10.0-browser` target framework

`WebClient` targets `net10.0-browser`, and that target framework selects the SDK's browser flavor across the whole
`WebClient -> SharedCode.Client/WebClientBase -> Metaplay.Client` reference graph: the compiler defines `BROWSER`,
which switches the SDK to the `ClientWebSocket` transport and the IndexedDB blob store, and compiles out the runtime
serializer codegen (unsupported on mono-wasm). `Metaplay.Client` multi-targets `net10.0;net10.0-browser`;
`SharedCode.Client` does too, so `tools/SerializerGen` can reference its plain-`net10.0` flavor. The build and publish
output lands under `bin/<config>/net10.0-browser/`. The `ClientPlatform` reported to the server is `WebGL`, a coarse
telemetry signal the SDK uses for both in-browser runtimes (Unity WebGL and managed WASM).

The client projects target only the browser, so a plain .NET project cannot reference them. Tests of client logic
compile the client's files in instead ([`testing.md`](testing.md#client-tests-without-a-browser)).

## The pre-built serializer

mono-wasm cannot generate the Metaplay serializer at runtime, so the client loads a pre-built
`Metaplay.Generated.Browser.dll`. The `WebClient` build generates it: the `GenerateBrowserSerializer` target in
`WebClient.csproj` runs `tools/SerializerGen` into `obj/<config>/net10.0-browser/MetaplaySerializer/` whenever the game
code, the SDK or the tool is newer than the DLL. So a change to `[MetaSerializable]` types, or an SDK upgrade, needs only a
WebClient rebuild, and nothing is committed. To run it by hand, pass the output directory:

```bash
dotnet run --project tools/SerializerGen -- <output directory>
```

## The built-in game config archive

The client looks for a built-in config archive at `wwwroot/Assets/SharedGameConfig.mpa`, the same file the Unity editor
writes into StreamingAssets during a player build. Online it is only a cache the SDK falls back from to the CDN, but
[offline mode](#offline-mode) has nothing else to load the config from. The SDK reads it over HTTP, with `HttpClient`,
rather than from a file system.

The config build writes it alongside the server's `StaticGameConfig.mpa`, in the form a live server hands out:
re-serialized so `[ServerOnly]` members are stripped. **Rebuild both whenever a sheet in
`GameConfigSource/` or a config class changes:** `dotnet run --project tools/GameConfigGen`.

## Offline mode

`?offline` runs the client with no game server: the session, player model and ticking are served in-process by
`WebClient/Integration/GameOfflineServer.cs`, against the built-in config archive. It stands in for the server's
`PlayerActor`, so a server-side reaction to a player action goes in both. It derives from
`WebClientBase/Integration/BlazorOfflineServer.cs`, which builds on the SDK's `DefaultOfflineServer`.

Offline mode has the player and nothing else. A world is an entity of its own on the game server, so offline there are
no worlds: the home view says "Clearings need a connection" in place of the clearing list, and a create or join is
refused. The player can see their name and things, change clothes, and on a local page open the `/dev/map` preview. A
rename, which the server decides, and mail, which an operator sends, need a game server too.

The mode is the SDK's `offline` web client environment, and `?offline` is the only way in. The offline player is kept in
the browser's storage between reloads, and the client service's `Reset()` deletes it. `Database:MasterVersion` resets
only the server's database, so after a change of the player's saved shape, an offline player saved before it may need
deleting: clear the page's site data in the browser.

## The start query

The SDK reads the page's query once, at startup: `?offline`, and `?wsPort=` and `?cdnPort=`, which point the local
environment at a server on other ports. In-app links and navigations go to plain paths, so the address loses that
query. To reload, call `StartPage.Reload` (`WebClientBase/Services/StartPage.cs`): it reloads at the app root with
the query the page was loaded with.

The game reads its own parameters ([development and test URL parameters](#development-and-test-url-parameters)) from
`StartPage.Query`, the parsed query the page was loaded with, so they hold on pages reached later:

```csharp
int? latencyMs = StartPage.Query.GetNonNegativeInt("latency");  // ?latency=200 gives 200, absent or not a number gives null
bool stall = StartPage.Query.Has("stall", "1");                 // true for ?stall=1
```

## Frame loop

The client runs on the browser's own frame loop. The SDK's `BrowserFrameLoop` runs a frame on each of the browser's
animation frames: the SDK takes in what the server sent, plays the world's ticks out and sends the player's pending
actions. Then the open page's own per-frame work runs, in its `OnFrame` override (`WebClient/Components/GamePageBase.cs`),
and the client service updates the UI. A slow timer keeps frames running when the browser gives a visible page no
animation frames, such as a covered window.

A hidden page gets no animation frames, so it counts as the game being paused, as a mobile game in the background does.
The SDK tells the server, which keeps the session waiting, and the world shows the player as away meanwhile. When the page
is shown again within the server's session linger (`Session:SessionLingerDuration`), the session goes on, and the first
frame plays out at once what the world did meanwhile. After longer, the client ends the session and reconnects on its own,
and the new session takes the player back into the world (`Rejoining`, under [the client service](#the-client-service)).
Once the page has been hidden for a minute past the linger, the SDK also drops the connection, and the server ends the
session a linger later, which takes the player out of the world until they are back.

## Pages and rendering

The routed pages, the game screen (`WebClient/Components/Pages/Home.razor`) and the `/dev/map` preview, derive from
`WebClient/Components/GamePageBase.cs`, which starts the client service and renders the page again on the service's
`OnStateChanged`. While connected, the service raises it on every frame (`RenderEveryFrame`), and each view that draws
the world renders only when what it drew from, the world's model and the drawing time, has changed
(`WorldView.Refresh`). The drawing time moves on almost every frame, so the map is drawn almost every frame, and it
pushes to its renderer only the parts that changed (`WorldMapView`). The merchant, trade and chat panels
(`MerchantPanel`, `TradePanel`, `ChatHud`) take the world from the world view as a parameter, rather than from the
client service, so they never run without a world. The wardrobe's panel is shared with the home view, so in a world it
reads the belongings from the client service's world instead (`WorldClothesChanger`). A game that stopped rendering
every frame would have to ask for a render on the world client's model and phase changes (`RequestRender()`), and run a
timer for what moves with time alone, such as a walking character.

The world is drawn at a time of its own, the same for every view in a frame: `WorldClient.DrawingTime`, which
`WorldClientContext` (`WebClient/Services/WorldClient.cs`) works out once a frame with
`WebClient/Services/WorldDrawingTime.cs`. The client plays each of the world's updates out as it arrives, so the model's time
moves in steps of up to a second, and the drawing time runs on between them
([`presence-and-movement.md`](presence-and-movement.md#drawing-between-updates)). Its rules:

- **The target** is the newest tick received, extrapolated by the client's monotonic clock since its update arrived.
- **Smoothing:** the drawing time follows the target, sped up or slowed down in proportion to how far off it is, by at
  most `ClientTimings.DrawingMaxRateChange`, so the jitter in when updates arrive is spread out rather than shown.
- **Far off,** beyond `ClientTimings.DrawingJumpOver`, it goes straight to the target: after a stall, or a hidden tab's
  return.
- **It never goes back:** a target behind it is waited for.
- **It holds** once no update has come for the send interval and a margin (`ClientTimings.DrawingHoldMargin`), since the
  connection is then probably stalling, and runs on with the next update.
- **It isn't held to the model's time,** so after an update that came sooner than the one before, it trails the model for a
  while.

What the client shows or checks against the world's time uses the drawing time, as the world would judge it then, such
as the map's characters, a crop's time left and the check before digging. The client can't read the server's send
interval (`GameTimings:WorldTickIntervalWithClients`), so it has a copy, `ClientTimings.WorldSendInterval`, which must
be changed with it; a shorter copy would stop the drawing before each send.

The client service chooses the screen to show (`GameScreenChooser` in `WebClient/Services/GameScreens.cs`). Until the first
session has a player to draw, one startup screen shows: `wwwroot/index.html`'s while the runtime downloads, with a
progress bar, and then the starter project's `StartupSplash`, which looks the same. Both are the starter's
`.mp-startup`, which `app.css` restyles for the light theme. After that the game screen stays on screen whatever the
connection does: between sessions the world's client keeps the model it had when the session ended
(`WorldClient.ShownModel`), so the map and the panels over it stay up under the connection dialog. The world screen shows
once the player's own character is in the world's model (`WorldClient.HasOwnCharacter`), which the world lets arrive once it
has accepted the player's check-in. Until then the entering screen shows, or the rejoin state while a new session takes the
player back; a request that fails goes back to the home view, which says why. Out of a world, the leaving screen shows
until the belongings are home, with no time limit and nothing to press: the client never asks for them, because the world
and the player's actor keep trying to bring them home. Leaving, entering and rejoining are the screens of
`LeavingView`, each a plain loading screen.

In a world, the inventory, the coins, the outfit and the allotments the client shows are the player's belongings in the
world's custody (`WorldModel.Custody.ByPlayer`), and actions go to the world only while the player is in it.

At home, the home view's header shows the player's name, which the player can change there
(`WebClient/Components/PlayerNameHeader.razor`): the client checks a new name with the same rules as the server
(`PlayerNames`) and sends the SDK's `PlayerChangeOwnNameRequest`. Other players see the new name from the player's next join.

Under the header come the clearing list, the player's mail ([below](#the-mail-at-home)), and the player's things
(`WebClient/Components/HomeBelongingsView.razor`), from `PlayerModel.Belongings`. The home view shows only once all of the
player's belongings are home, so they are everything the player has:

- **The wardrobe**, the same component as the in-world wardrobe sheet's
  ([`inventory-and-outfit.md`](inventory-and-outfit.md#how-the-client-shows-them)). At home it runs the player's own actions
  (`PlayerWearItem`, `PlayerTakeOffItem`), which are refused unless all of the belongings are home (`PlayerCustody.IsHome`),
  as a join is: the check-in takes the belongings as they are when it runs, so no change can be made after it until they are
  home again.
- **The inventory**, in the same order as the in-world inventory sheet (`InventoryOrder`, `HomeInventory`). Nothing can be
  done with it here.

The names, icons and art come from the player's own config, as there is no world's config at home. Like a world's views,
the things view checks on every frame, and builds what it shows again and renders it only when the belongings or the
config have changed (`HomeInventory`, `WardrobeContents`).

### The mail at home

The home view lists the player's in-game mail (`PlayerModel.MailInbox`, the SDK's) between the clearing list and the things
(`WebClient/Components/Mail/HomeMailView.razor`), the newest first. An operator sends mail from the LiveOps Dashboard, to the
player or as a broadcast, with the game's reward as attachments: `RewardItems` (`SharedCode/Mail/PlayerRewards.cs`), items of
one type, which go into the inventory at home. Claim sends the SDK's `PlayerConsumeMail`, and Delete its `PlayerDeleteMail`.
As with the things, the list is built again and rendered only when it has changed (`HomeMail`).

The home view marks each mail as read as it shows it, with the SDK's `PlayerToggleMailIsRead`. The action changes only the
mail's read flag and none of the belongings, so it needs no check of where the belongings are.

Mail is claimed only here, so a claim adds the items to everything the player has. Mail that arrives while the player is
in a world waits in the inbox. The server doesn't check where a claim comes from, because a claim made in a world adds
the items at home, where they wait and are merged in as the belongings come back.

In a world, the "Leave clearing" button in the bottom bar shows a badge with the number of unread mails
(`WebClient/Components/Mail/UnreadMail.cs`). Because the home view marks the mail as read, the badge counts the mail that has
arrived since the player was last home, and mail that arrives during the visit shows on it at once.

## The client service

`WebClient/Services/MetaplayClientService.cs` is the game's client service. It derives from
`WebClientBase/Services/MetaplayClientServiceBase.cs`, which runs the frames and the connection:

- `CreateClient` creates the Metaplay client with the world's client (`WebClient/Services/WorldClient.cs`) as an
  additional sub-client, and listens to the messages the player's actor sends outside any entity's timeline: the world
  list, and a create or join that didn't happen.
- `ExecuteAction` runs a player action at once, between frames, and returns its result; the SDK sends it at the start of
  the next frame. A world action is queued and sent the same way (`EnqueueWorldAction`), but runs on the client only
  when the server's copy comes back ([`worlds.md`](worlds.md#world-actions)).
- `RefreshWorldList` asks for the world list with a player action, `PlayerRequestWorldList`, which is refused unless all of
  the player's belongings are home. The player's actor answers in a message of its own, `WorldListAnswer`
  ([`worlds.md`](worlds.md#finding-a-world-the-world-list)). Within a session the answer always comes, so the client waits
  for it with no time limit; a new session fetches afresh.
- `IsOfflineMode` says whether the client runs offline; anything that needs a server-side entity checks it first.
- `Rejoining` is the world a new session takes the player back into, the one the player's model names
  (`PlayerModel.WorldToRejoin`, [`worlds.md`](worlds.md#leaving-and-coming-back)). While it is set, the screen is the rejoin
  state ("Rejoining <clearing>…") in place of leaving and of the home view; once the belongings are home
  (`PlayerCustody.IsHome`), the client sends an ordinary `PlayerJoinWorld`. The rejoin ends in the world, or at the home
  view with a note that says why (`LastRejoinFailure`).
- `IsUnhealthy` is set while the session's connection is degraded and the SDK tries to restore it. `ConnectionWarning`
  then says "Connection unhealthy", and the game stays usable, because the restore often succeeds.
- `Reset()` disconnects and deletes the credentials and the offline player. Reload afterwards (`StartPage.Reload`) to
  start as a new player. Otherwise the credentials persist across reloads in the SDK's browser blob store, so the same
  guest account is reused. The store belongs to the page's origin, so the same browser on another address, such as a
  deployed client, is another guest.

## Connection handling

The client service connects, and reconnects after a lost session as the SDK recommends. Pages don't check the
connection: the starter project's `ConnectionWarning` and `ConnectionOverlay`, mounted once in `App.razor`, show it over
the whole app. The warning says "Connection unhealthy" at the top of the screen while the connection is degraded
(`IsUnhealthy`), and the overlay shows a lost session as a modal dialog. The dialog is the starter's `GameDialog`
(`WebClientBase/Components/GameDialog.razor`): the page behind it, the world included, takes no input until it closes,
and the player cannot dismiss it.

What happens after a loss follows the SDK's `ConnectionLostEvent`. When its `AutoReconnectRecommended` is set, the
client reconnects on its own, with a "Reconnecting…" dialog, up to `MaxAutoReconnects` times in a row
(`MetaplayClientServiceBase`) and waiting longer each time.
Otherwise the dialog shows the SDK's reason and waits for the player: "Reconnect" when the service's `CanReconnect` says
reconnecting can help, "Play here" when another tab or device took over the session (`LoggedInElsewhere`), and "Reload"
when the client is too old for the server. So two tabs on one account don't take the session from each other over and
over: the one that lost it waits until the player chooses to play there. The dialog also waits for the player after a
network loss, once the SDK has given up resuming the session, and after a world's crash. A world that restarts onto a
newly published game config ends the session with the SDK's "game config updated" reason, and the dialog says "Down for
maintenance", with a Reconnect button. Whatever the loss, the next session takes the player back into the world they
were in (`Rejoining`, above).

If `CreateClient` throws, the dialog says "Could not start" and offers Reload, and the browser console shows the
exception. The service creates the client only once per page, so fix the error and reload.

The SDK does not recommend reconnecting after a network failure, so the dialog waits for the player.
`MetaplayClientServiceBase` then reconnects without the player when the page shows again. A hidden page notices a loss
only once it shows, so a return also counts for a network failure soon after it (`ReconnectRules.ReturnWindow`). It
never reconnects a session another tab or device took, one the server ended, or a failure on the client itself
(`WebClientBase/Services/ReconnectRules.cs`). A player who goes on in another tab after a network failure, and then
shows this one again, moves the session back here. The network coming back alone does not reconnect, because nobody may
be at the page.

## Styles

The styles are plain CSS, with no CSS framework, and the page loads no styles or fonts from another origin.
`WebClientBase/wwwroot/css/app-base.css` is the starter project's base: the display font (Lilita One, served with the
client, in `WebClientBase/wwwroot/fonts/` with its license), a short element reset, the page frame, which does not
scroll, zoom or select text, the motion toolkit (`.font-display`, `.animate-*`, `.btn-glossy`) and the styles of
`WebClientBase`'s components, whose classes are prefixed `mp-`. Text uses the system's UI font. The game's own styles
load after it, so they win at equal specificity: `WebClient/wwwroot/app.css` (the light theme's overrides of the base,
the page column, the screens around the world and the world's HUD) and `wwwroot/css/*.css` (one per feature). The
colours are the theme's CSS variables (`--bg-primary`, `--text-secondary`, `--accent-blue`, ...), which `app-base.css`
gives defaults and `app.css` sets for the game; use the variables rather than colour values, so a theme change reaches
all screens.

## The clearing's screen

What lies over the map (`WebClient/Components/Map/WorldMapView.razor`, filled by `WorldView.razor`) is placed from a few fixed
sizes, the CSS variables on `.world-map-overlay` in `app.css`, so that nothing moves when something else comes or goes:

- **The top bar**, and under it the treasure's hint and **the notes**: what the world view, the items HUD, the trade panel
  and the merchant have to say for a moment, such as a refusal or a sale. They share one list (`WebClient/Components/MapNotes.cs`), which the
  world view owns and gives to the HUD and the panels, and which `MapNotesView.razor` shows in a column nothing else is
  laid out against. A new note goes at the bottom; each stays up for its source's time, and at most three are up
  (`MapNotes.MaxShown`). The column stays in view over an open sheet, and taps go through it to the map. It is one live
  region (`role="log"`), which announces the notes added.
- **The bottom bar**, as tall as `--map-bar-height` whatever its buttons say.
- **The controls column** at the right edge, `--map-controls-width` wide: the Dig button over the quick pan buttons ("Me",
  "Merchant", and "My allotment" last). It stands on the bar at the bar's height, out of the bottom slot's flow, and keeps room
  for all three pan buttons, so it holds still in every state.
- **The lane** left of the column, above the bar: the pills (pick up, harvest, the allotment, the merchant, a trade) and
  a trade's prompts, stacking up from the bar. Their text wraps onto another line rather than being cut, so a long name
  shows whole.
- **The sheets**, every panel (the inventory, the chat, the wardrobe, the merchant's, the allotment's and the trade):
  `.bottom-sheet`, which comes up from the bottom of the screen over the bar and the column, one at a time, so a tap
  beside it can't land on the map. A sheet's containing block is the overlay, so nothing between the two may be
  positioned. The trade, the merchant's and the allotment's sheets have a fixed frame (`.has-frame`, with
  `.bottom-sheet-body` and `.bottom-sheet-footer`): one height for the three, whatever they show, with the header at the
  top, what the player can do in a footer at the bottom, and the rest scrolling between them. What the footer says about
  an action sits above it, so the action's button stays put.
- **The lift.** While a sheet is open, the map's camera keeps the player's character in the middle of the part of the map
  between the top bar and the sheet: in a trade, the other trader stands in view beside it. The map finds the sheet by
  `.bottom-sheet` and the bar as the first element of its top slot, and measures them as a sheet opens, closes or changes
  size, so the lift follows each sheet's actual height (`coverFraming` in `WebClient/wwwroot/js/world-map.js`). The camera
  eases there and back, and a view the player has panned away from their character stays where it is. The map publishes
  `data-camera-easing` while the camera eases, and a test's tap waits it out (`GamePlayer.TapTileAsync`).
- **The zoom** goes between fixed sizes of a tile in CSS pixels (`TILE_PX_FARTHEST` and `TILE_PX_NEAREST` in
  `world-map.js`), whatever the size of the map and of the screen: about 30 tiles across a phone at the farthest. Along
  a side where the map is shorter than the view, the camera centres the map (`clampCamera`), and the view shows one
  background colour (`COLOR_OUTSIDE`) past the map's edges.

## Running it

1. **Start the game server** (`metaplay dev server`). It exposes the WebSocket listener on port 9380 by default, where
   the client on a local page connects.
2. **Run the client:** `dotnet run --project WebClient/WebClient.csproj` serves it on http://localhost:5290. The page
   boots as WebAssembly, connects, and creates a guest session, and the client logs the player's id to the browser
   console as each session starts. For day-to-day development, `dotnet watch` does the same and rebuilds the client when
   a file changes, applying the change to the open page where it can, or reloading it. Both bind to all interfaces
   (`WebClient/Properties/launchSettings.json`), so a phone on the same network can open the client at the machine's LAN
   address, if the firewall lets ports 5290, 9380 and 5552 in. The last is the local server's CDN, which serves a config
   published over the air.

`wwwroot/metaplay-endpoints.json` is empty on purpose: a local page with the empty file connects to the game server on its
own host, and `metaplay deploy webclient` replaces it with the deployed environment's.

In an IDE, `CropsAndClearings.slnx` holds every project; Rider's run configurations (`.run/`) and Visual Studio's
`CropsAndClearings.slnLaunch` start the server and the client together.

## Development and test URL parameters

The page URL takes a few parameters for development and for the E2E suite. Each is read once, when the page loads ([the
start query](#the-start-query)), except those of the `/dev/map` preview, which reads them from its own address.
`?grant=` and the development create act only where the player may run development actions, and the server refuses them
elsewhere; the rest change only what this page does, and grant nothing the server wouldn't allow anyway.

| Parameter | What it does | Where |
|---|---|---|
| `?offline` | Runs with no game server ([offline mode](#offline-mode)). | The SDK's `DefaultEnvironmentConfigProvider` |
| `?wsPort=`, `?cdnPort=` | Point a local page at a game server on other ports; the E2E harness adds them. | The SDK's `DefaultEnvironmentConfigProvider` |
| `?timings=e2e` | The client's own short timings (bubbles, the idle flush); the suite adds it to every page. | `WebClient/Services/ClientTimings.cs` |
| `?latency=<ms>` | Delays every message, half each way, to see the client as on a real network. | `WebClient/Services/SimulatedLatency.cs` |
| `?jitter=<ms>` | Varies that delay: every `SimulatedLatency.JitterInterval` a new one is drawn between the latency and the latency plus the jitter, and messages keep their order, one held back holding back those behind it (works without `?latency=` too). | `WebClient/Services/SimulatedLatency.cs` |
| `?stall=1` | Lets the page stall and resume the connection on demand, which also marks it unhealthy. | `WebClient/Services/SimulatedStall.cs` |
| `?grant=carrot:2,shovel:1` | Gives the player those items on the page's first session (development-only action). | `WebClient/Services/DevGrantFromUrl.cs` |
| `?merchantAnywhere=1` | Offers the merchant's sheet anywhere, so a test can see the world refuse an order away from the merchant. | `WebClient/Components/Merchant/MerchantPanel.razor` |
| `?devPlayerLimit=<n>` | The player limit the development "Create clearing" button gives the new world. | `WebClient/Components/WorldListView.razor` |

The page's script can also join a world from wherever the page is, where the UI has no world list to join from: offline, and
inside a world or while the player's belongings are on their way back from one, where the join is refused
(`WorldJoinFailure.BelongingsAway`): `DotNet.invokeMethodAsync('WebClient', 'JoinWorldFromPage', 'World:0123456789')`
(`WebClient/Services/PageHooks.cs`). It sends the same join any client could.

`/dev/map` is a development-only preview of the map renderer with stand-ins on scripted routes, for working on the map
without a world; it takes `?layout=<id>` (the layout to draw, the config's first by default; the stand-ins and items are
placed around the layout's spawn point), `?allotment=<label>` (an allotment for "you" to own), `?you=x,y`, `?roundTrip=`,
`?silent=1`, `?holdDrops=1`, `?notes=1`, which adds a button for each source of the notes over the map that shows a
stand-in note from it, and `?holdNotes=1`, which keeps each note up until another takes it down
(`WebClient/Components/Pages/DevMapPreview.razor`). It is shown where the player may run
development actions, or in offline mode on a local page. A route is only a route to a server that answers it with
`index.html`, as the dev server and the E2E harness's static server do; the CDN a deployed client is on does not,
so there the preview can't be opened.

## Tests

- Client tests without a browser: `GameScreenChooserTests` (the choice of screen), `WorldDrawingTimeTests` (the drawing
  time), `ReconnectRulesTests` and `QueryParametersTests` (the starter project's reconnect rules and start query), and
  `HomeMailTests`, `UnreadMailTests` and `MapNotesTests`.
- Browser tests: `HomePageTests` (the start screen), `OfflineModeTests`, `ConnectionOverlayTests` (what the player sees when
  the connection falters), `SlowConnectionTests` (`?latency=`), `CloudHostingTests` (the endpoints file of a deployed
  client), `PlayerNameTests`, `HomeBelongingsViewTests` and `HomeMailViewTests` (the home view), `MapNotesViewTests`,
  `SheetLiftTests` and `ZoomedOutTests` (the clearing's screen), and `WorldMapTests` (the `/dev/map` preview).

All of them are in `WebClient.Tests/`.

## See also

- [`worlds.md`](worlds.md): the world list, joining, leaving and rejoining that the client's screens follow.
- [`presence-and-movement.md`](presence-and-movement.md#drawing-between-updates): why the world is drawn at a time of its own.
- [`testing.md`](testing.md): the browser tests, and the E2E harness that runs them.
