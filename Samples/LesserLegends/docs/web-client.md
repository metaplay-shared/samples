# The web client

The web client runs **entirely in the browser** as a Blazor WebAssembly app. The Metaplay game client (connection,
`PlayerModel`, actions) executes client-side and talks to the game server over a WebSocket. There is no server-side
Blazor circuit. `WebClient/` is the game's app, and `WebClientBase/` the game-independent part it builds on
([`project-structure.md`](project-structure.md)).

This doc covers the platform every screen builds on. The game's screens are in
[`design/screens.md`](design/screens.md), how the client follows a battle in
[`design/battle-client.md`](design/battle-client.md), and the 3D views in [`design/3d-views.md`](design/3d-views.md).

**Browsers.** The client needs Chromium 114, Safari 17 or Firefox 126 or later: the connection warning uses the
popover API, and the home screen's panel scales with CSS `zoom`.

## The browser build

**The target framework.** `WebClient` targets `net10.0-browser`, and that selects the SDK's browser flavor across
the whole `WebClient -> SharedCode.Client/WebClientBase -> Metaplay.Client` reference graph: the compiler defines
`BROWSER`, which switches the SDK to the `ClientWebSocket` transport and the `localStorage` blob store, and compiles out
the runtime serializer codegen, which mono-wasm does not support. `Metaplay.Client` and `SharedCode.Client` also
target plain `net10.0`, so `tools/SerializerGen` can reference them. The client projects themselves target only the
browser, so a plain .NET project cannot reference them, and tests of client logic compile the client's files in
instead ([`testing.md`](testing.md#client-tests-without-a-browser)).

**The pre-built serializer.** mono-wasm cannot generate the Metaplay serializer at runtime, so the client loads a
pre-built `Metaplay.Generated.Browser.dll`. The `WebClient` build generates it: the `GenerateBrowserSerializer`
target in `WebClient.csproj` runs `tools/SerializerGen` into `obj/` whenever the game code, the SDK or the tool is
newer than the DLL. The generator skips the compile when the generated source has not changed. Nothing is
committed.

**The built-in config archive.** The client carries a config archive at `wwwroot/Assets/SharedGameConfig.mpa`.
Online it is only a cache the SDK falls back from to the CDN, but offline mode has nothing else to load the config
from. The config build writes it alongside the server's archive, in the form a live server hands out: re-serialized
so `[ServerOnly]` members are stripped
([`design/game-config.md`](design/game-config.md#both-archives-are-committed)).

**The page's scripts.** The scripts the page runs outside .NET, such as the bridges to the 3D board, the hand's
motion and the store app's live update, are TypeScript in `WebClient/scripts/`. Their build writes each to the file of
the same name in `wwwroot/`, minified and committed, so the web client builds without Node. Each stays one ES module
of its own, which imports the others and the board's bundle by their served names, so the page downloads the same
files as it would hand-written ones. Rebuild after changing them, and commit what the build writes:

```bash
vp run build:scripts      # writes WebClient/wwwroot/<script>.js
```

`vp test` fails while the committed scripts are not what the sources build (`WebClient/scripts/build.test.ts`).

**Static assets** under `wwwroot/` are loaded over HTTP with `HttpClient`, not from a file system.

## Offline mode

`?offline` runs the client with no game server: the session, the player model and its ticking are served in-process
by `WebClient/Integration/GameOfflineServer.cs`, against the built-in config archive. It has no battles: every request for one fails, so the mode covers the home
and deck screens. It stands in for the server's
`PlayerActor`, so a server-side reaction to a player action goes in both.

The mode is the SDK's `offline` web client environment, whose empty `ServerHost` is what the SDK reads as offline.
It is never detected from the page, so `?offline` is the only way in. The offline player is kept in the SDK's browser
blob store (`localStorage`) between reloads. The client service's `IsOfflineMode` tells whether the client runs offline.

## The start query

The SDK reads the page's query once, at startup: `?offline`, and `?wsPort=` and `?cdnPort=`, which point the local
environment at a server on other ports. In-app links and navigations go to plain paths, so the address loses the
query. To reload, call `StartPage.Reload` (`WebClientBase/Services/StartPage.cs`): it reloads at the app root with
the query the page was loaded with.

The game adds settings of its own, for the browser tests. The C# ones are read from `StartPage.Query`, the parsed
query the page was loaded with, so they hold on pages reached later (`Services/StartQuery.cs`).

| Query | Effect |
|---|---|
| `?speed=` | Scales the time the board's playback takes. The tests speed it up, and a test that watches one playback slows it down on the running page with the `SetPlaybackSpeed` hook. |
| `?renderer=lite` | Draws the 3D views cheaply: the Sea Chart without its costliest effects and only when it changes, and, where WebGL draws in software, the board without its effects and at a low frame rate. It is not a quality setting for players. `board/render-config.ts` holds the presets. |
| `?chart=off` | Leaves the Sea Chart out: its art is not preloaded and it is not built. |
| `?lane=` | The lane of the co-op queue this page's searches wait in: the queue pairs only searches of the same lane ([`matchmaking.md`](design/matchmaking.md#pairing)). Each co-op browser test takes a lane of its own, so tests that search at the same time are not paired with each other. |
| `?transition=0` | Turns off the battle's entrance, so a battle takes the screen as soon as it attaches. |
| `?connectTimeout=` | How many seconds each connection attempt keeps retrying before it gives up, in place of the SDK's `ConnectionConfig.SessionConnectTimeout`. It applies to the first connection and to every reconnect. |
| `?publicApiPort=` | The port of the game server's public web API on a page served from a loopback address, in place of the SDK's default. The [guest handover](design/installed-web-app.md#carrying-a-guest-into-the-installed-app) uses it. |

## The frame loop

The client runs on the browser's own frame loop. The SDK's `BrowserFrameLoop` runs a frame on each animation frame
once the client service starts it: the SDK takes in what the server sent, advances the game and sends the player's
pending actions. Then the open page's own per-frame work runs, in its `OnFrame` override, and the client service
updates the UI. A slow timer keeps frames running when the browser leaves a visible page without animation frames,
such as a covered window.

A hidden page gets no animation frames, so it counts as the game being paused, as a mobile game in the background
does. The SDK sends what is pending, tells the server, which keeps the session waiting for a while, and saves the
offline player. When the page is shown again, the session continues; after a long time hidden, the client
reconnects.

## Pages and rendering

A routed page derives from `WebClient/Components/GamePageBase.cs` (`@inherits GamePageBase`). It starts the client
service when the page opens, so a page opened by its own URL connects too, and renders the page again on the
client service's `OnStateChanged`.

**This game renders on change, not every frame.** `RenderEveryFrame` in `WebClient/Services/MetaplayClientService.cs`
returns false, so a page renders when the connection status changes and after a client action. Any other change the
UI shows, in `GameTick` or in a server action, on the player model or another entity's model, must reach the UI
through `RequestRender()`, typically from a model client listener. The base class's default renders on every frame
while connected, which suits a game where much changes on screen. A clock that must move without the screen
rendering sits in a `Ticker` (`Components/Ticker.razor`), which renders only its own content, on a timer of its own.

## Dialogs

Every modal dialog is `WebClientBase/Components/GameDialog.razor`. The game's dialogs use it through
`Components/Modal.razor`, which adds the comic-print panel (`.ll-modal`) and the back button's scope. The battle's
result and the store app's update dialog use `GameDialog` directly.

- Render a dialog only while it is open. The screen behind it is inert, Tab stays inside it, and focus goes back to
  the control that opened it when it closes.
- With `OnClose`, Escape and a press on the dimmed area call it. Without `OnClose`, the player cannot dismiss the
  dialog, as with a battle's result.
- A `Topmost` dialog, such as the connection overlay's, stays above the ones that open after it. So do open
  popovers, which is why the turn-the-device prompt and the tap hint card are popovers. Blazor's error bar opens as
  a modal dialog of its own (`index.html`), so its Reload is never under a dialog.

## The client service

`WebClient/Services/MetaplayClientService.cs` is the game's client service. It derives from
`WebClientBase/Services/MetaplayClientServiceBase.cs`, which runs the frames and the connection.

- **`ExecuteAction`** queues a player action to run after the current event handler, and returns null. The queue
  runs each piece of work after the one before, because the SDK's main-thread scheduler
  (`MetaplaySDK.RunOnMainThreadAsync`) is the thread pool's in the browser and does not promise to keep order. A
  message whose meaning depends on the actions before it, such as the request for a battle, is queued behind them
  and sends them first (`PlayerContext.FlushActions()`): a message is sent at once, and actions only at the start of
  the next frame. The base class's `ExecuteAction` runs the action at once and returns its result.
- **`StartAfterHandover`** is how the pages start the service. It runs the guest handover's exchange, which may
  store the credential the first session logs in with, and then the base's `Start`, which creates the client.
- **`OnSessionStarted`** is where the game wires up its model listeners. **`OnSessionEnded`** is where it drops
  what belonged to the session, such as requests whose responses will not arrive.
- **`IsUnhealthy`** is set while the session's connection is degraded and the SDK tries to restore it.
  `ConnectionWarning` then says "Connection unhealthy" at the top of the screen, and the game stays usable, because
  the restore often succeeds.
- **`Reset()`** disconnects and deletes the credentials and the offline player. Reload afterwards to start as a new
  player. Until then the credentials persist across reloads in the SDK's browser blob store, so the same guest
  account is reused.

## Startup screen

`wwwroot/index.html` shows a startup screen while the runtime downloads, with a progress bar
(`WebClientBase/wwwroot/js/startup-progress.js`), and `StartupSplash` shows the same screen until the first session
has a player. Both use `.mp-startup`, which `app.css` draws as the game's splash. In the store app the live update
shows its progress and its dialogs on the same screen (`scripts/live-update.ts`).

While .NET starts, `index.html` also preloads the 3D module and builds the Sea Chart
([`design/3d-views.md`](design/3d-views.md#loading)).

## Connection handling

The client service connects, and reconnects after a lost session as the SDK recommends. Pages do not check the
connection: until the first session has a player to draw, a page shows `StartupSplash`, and after that
`ConnectionOverlay`, mounted once in `App.razor`, shows a lost session over the whole app as a modal dialog.

What happens after a loss follows the SDK's `ConnectionLostEvent`:

- **`AutoReconnectRecommended` is set:** the client reconnects on its own, with a "Reconnecting…" dialog, a few
  times in a row and waiting longer each time. Override `ShouldReconnectAutomatically` to reconnect in more
  cases, and `MaxAutoReconnects` to change the count.
- **Otherwise** the dialog shows the SDK's reason (`EnglishLocalizedReason`) and waits for the player. It offers
  "Reconnect" when the service's `CanReconnect` says reconnecting can help, "Play here" when another tab or device
  took over the session (`ConnectionLostReason.LoggedInElsewhere`), and "Reload" when the client is too old for the
  server.
- **A network failure** is not one the SDK recommends reconnecting after, so the dialog waits. The base service
  then reconnects without the player when the page shows again, as when the app returns from the background. A
  hidden page notices a loss only once it shows, so a return also counts for a network failure in the minute after
  it. The network coming back alone does not reconnect, because nobody may be at the page. The service never
  reconnects on its own a session another tab or device took, one the server ended, or a failure on the client
  itself (`WebClientBase/Services/ReconnectRules.cs`).
- **A desync of a multiplayer entity's model** is a game bug, and gets the SDK's default handling: the dialog
  offers Reconnect, which fetches a fresh model.
- **`CreateClient` throws:** the dialog says "Could not start" and offers Reload, and the browser console shows the
  exception. The service creates the client only once per page.
- **In the store app,** the Reload offered to a client too old for the server runs the app's live update. An app
  that does not update its client gets the game's own dialog instead, which sends the player to the store
  ([`design/store-app.md`](design/store-app.md#what-the-wrapper-changes)). The game's client service hides that
  loss from the overlay in its own implementation of `IMetaplayConnectionService.ConnectionLost`, which the overlay
  reads.

## Styles

The styles are plain CSS, with no CSS framework. Text uses the system's UI font. The display font and the ability
cards' fonts are served with the client, so the page loads no styles or fonts from another origin.

- `WebClientBase/wwwroot/css/app-base.css` holds the base styles: the display font, an element reset, the page
  frame, a motion toolkit and the styles of `WebClientBase`'s components, whose classes are prefixed `mp-`.
- `WebClient/wwwroot/app.css` holds the game's styles. It loads after `app-base.css`, so its rules win at equal
  specificity.
- The colors are the theme's CSS variables (`--bg-primary`, `--accent-blue`, ...), which
  `app-base.css` gives defaults and `app.css` sets for the game. Use the variables, not color values, so a theme
  change reaches all screens.

How a screen is laid out is in [`screen-layout.md`](screen-layout.md), and the game's look in
[`design/ui-style-guide.md`](design/ui-style-guide.md).
