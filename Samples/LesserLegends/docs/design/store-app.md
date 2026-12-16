# The store app

How the web client is wrapped as an app for the App Store and Google Play, and what that changes.

**Status: built for Android and run in the Android emulator; the iOS project is generated and not yet built.** Nothing
here has been tried on a real tablet, in a store, or against a cloud environment. It builds on the installed web app
([`installed-web-app.md`](installed-web-app.md)). What remains to be checked is listed at the end.

## What the wrapper is

[Capacitor](https://capacitorjs.com) packages a web app's files inside a native app. The app is a single screen
that shows those files in the system's own web view: WKWebView on an iPad, Chrome's WebView on Android. The game
inside is the published web client, file for file. So the wrapper does not make the game faster or change how it
plays: the board is drawn by the same engine as in the browser, and every input rule in [`input.md`](input.md)
applies unchanged.

**One client, two ways to deliver it.** The web client is built once. The CDN deploy serves it to browsers and
installed web apps. The store app carries a copy of the same publish output, and on every start fetches the newest
one from the CDN ([Live update](#live-update)). What the wrapper adds is switched on at run time, where the client
finds it is running inside the wrapper. There is no second build of the client and no second code path through the
game.

## Why have it

- **A player finds the game in a store.** That is the main reason.
- **The game is full screen for everyone.** A web app is only free of the browser's interface for a player who
  knows to add it to the home screen. A store app always is.
- **The status bar can be hidden and the screen held in landscape.** An installed web app can do neither on an
  iPad.
- **A guest is kept.** The app's storage belongs to the app. It is not shared with a browser, and it is not cleared
  for going unvisited.
- **It is where native features would go later**: push notifications and purchases. Neither is built.

## What is different inside the wrapper

**The client is given its server.** In a browser, the deploy writes a small file next to the client that names the
game server and the CDN. Inside the wrapper the page's address is the device itself, and a client with no such file
would look for a game server there. So the app carries the file, filled in for one environment. An app build belongs
to that environment.

**The app makes its requests to the CDN itself.** The page no longer comes from the CDN, so in the web view its
requests to the CDN, for the game config, the SDK's connection check and the live update's manifest, would be
cross-origin, and would fail unless the CDN answered the app's origin with CORS headers. Metaplay's deploy has no
setting for those headers, and an environment's storage refuses changes to its CORS rules, so the app does not depend
on them: it makes the page's reads from other hosts, its GET fetches over http and https, with its own HTTP client,
which no origin rule applies to, and leaves the client's own files and every other request to the web view. Those reads
skip the web view's HTTP cache, and on Android the app's HTTP client decodes gzip and not Brotli, so a host the client
reads from in the app must not serve it Brotli-compressed. The connection to the game
server is a WebSocket, which has no such rule. The game's web API
would be cross-origin too; the client does not call it.

## What the wrapper changes

Everything below does nothing in a browser.

- **Full screen, in landscape.** The status bar and Android's navigation bar are hidden from the start; a swipe from
  the edge shows them for a moment. Both platforms ask for landscape, and where the lock holds, turning the tablet
  upright does nothing. Android marks the app a game, because Android 16 otherwise lets a large screen ignore the
  lock. A display set to ignore orientation requests (`wm set-ignore-orientation-request`), as the Android 15
  [Pixel Tablet emulator](../publishing.md#the-android-emulator-under-wsl2) is, ignores it too: the app is shown in a
  landscape box on the upright screen, and the page asks the player to turn the tablet.
- **The game keeps its own text size on Android.** The system's font size does not change the page, and changing the
  font size or the bold text setting does not restart the game. The game already sizes its text for a finger, and its
  layout is drawn for that size.
- **Android's back button acts in the game.** In a battle it opens the menu, which holds the way out of the battle,
  and pressed again it closes the menu. It closes the menu and the home screen's dialogs, answers
  Stay or Cancel to the menu's questions, cancels a search for a
  partner and leaves the deck screen. On the home screen itself it does nothing, where the system would close the app,
  and it does nothing while a dialog that must be answered is open. On the startup screen it closes the app.
- **The home indicator stays out of the way on an iPad.** The hand of cards sits on the bottom edge, so the indicator
  fades and the first swipe up from that edge goes to the game. A second swipe leaves the app.
- **No Install in the menu.** The app is installed already.
- **"Update the app".** A client the server refuses as too old in an app that does not update itself gets a dialog
  that sends the player to the app's store page, in place of the browser's Reload. The game shows it in place of the
  shared connection overlay's dialog for that loss ([`web-client.md`](../web-client.md#connection-handling)). In an
  app that updates itself, the Reload runs the live update. An app too old for the deployed client is sent to the
  store at the start.

## Live update

The app starts the newest deployed client, as a browser does, without a store release.

**On every start**, before the client starts, the app fetches a small manifest next to the client on the CDN: the
client's version, the oldest app build that can run it, and every file with its hash. Every publish of the web client
writes it, so no deploy goes without it. The CDN serves it gzip-compressed, not Brotli-compressed as the client's
other files, for the app's HTTP client on Android ([above](#what-is-different-inside-the-wrapper)). Then:

- **The same version as the copy it runs**, or **no manifest within a short wait** (no network, or the CDN not
  answering): the copy the app has starts. Without network the game cannot be played either way, so the app does not
  wait longer. A CDN that answers that it has no manifest (an error status other than 5xx, 408 or 429) leaves the
  app as one that does not update itself.
- **A manifest that is not valid**: the app shows "The game could not be loaded" with a Retry, and the copy it has
  does not start.
- **A newer version**: the app downloads the files whose hash differs from those it already has, checks each hash,
  and switches to the new copy, while the loading spinner shows how much it downloads. Then the new client starts,
  without reading the manifest again.
- **A version for a newer app build**, or a manifest of a format only a newer app reads: in place of the loading
  spinner, the app asks the player to update it, with a way to the store. The copy the app has does not start, as no
  player could get past that.

**Only changed files are downloaded.** The .NET runtime, the assemblies and the board's art are named by their content
and rarely change, so a typical client change downloads a small fraction of the client.
A file the app carries or has downloaded before is copied from it, and the CDN's compressed copies are what travel.

**A copy whose own check cannot run**, as when a deployed client uses something the device's web view lacks, sends the
app back to the copy it carries, which checks for the next deploy, and the app does not switch to that version again
until it is started again.

**A failed download is tried again**, and files already downloaded are kept. If it keeps failing, the player is shown
what failed, with a Retry. The app does not start an older client while it knows a newer one is deployed, because
the server may no longer accept the older one.

**The new copy is served from the same address as the built-in one**, so the game's storage, and the guest in it, are
the same before and after. The app's own files, its game server, its App Store id and the page it shows in place of
the game, are taken from the copy it carries, since the deploy's are written only at upload.

**It uses an open-source plugin, with nothing sent anywhere but the CDN.** `@capgo/capacitor-updater` downloads,
checks and switches copies. Its maker also sells a service that checks for updates and collects statistics; every part
that would reach that service is turned off, and the app decides when to update by itself. The plugin can also switch
back to an earlier copy when a new one fails to start; the page reports at once that it started, so that never
applies to a client that runs at all.

## The version rule

**The client updates itself; the app updates through the store.** An app runs the newest client at its next start,
so a change of the client or of shared logic needs no store release, and is deployed as for a browser. What only a
store release changes is the native app around the client: its plugins and its settings. That is the one real cost
of the wrapper, and it is left for native changes:

- **A client that needs something only a newer app has,** such as a new plugin, names the oldest app build that
  can run it. An older app does not download it, and asks the player to update the app from the store. Such a
  change is released in stages: the new app first, and the client that needs it once players have had time to
  update.
- **A client the server refuses as too old** reloads, as in a browser, which runs the live update and fetches the
  new client. Only an app that does not update itself is sent to the store for it.

The steps are in [`publishing.md`](../publishing.md#the-version-rule).

## Platforms

Android comes first, because the Android app can be built on the machines the game is developed on. The iOS app is
the same project, and building it needs a Mac.

**The Android app supports Android 12 and later, with Android System WebView 120 or later.** The game is WebAssembly
with a WebGL board, built and tested on current Chrome only, so the app is offered only to devices recent enough to
run it well. Google Play does not offer the app to a device below Android 12. The WebView updates through Google Play
apart from Android itself, so a device can be new enough and still have an old WebView. On such a device the app shows
a page of its own in place of the game, which asks the player to update Android System WebView and Chrome from Google
Play and open the game again. The same page is shown if the game's own page ever fails to load. iOS shows it
then too, with a text that names no Android app and asks the player only to open the game again.

## What only a device can show

The browser tests cover what a page can decide: given the wrapper's bridge, the client marks itself, hides the Install
link and answers the back button. Their live update tests give the app a manifest and record what the plugin is asked
to download. Everything else was checked by hand in the Android emulator: the system bars, the text size against the
system font size, starting and playing against a local game server, the back button, a guest kept across launches, no
network at launch, the update dialog, and the live update from a local stand-in for the CDN: a change downloaded and
started with the guest kept, a download cut off and resumed, a file that does not match its hash shown with a Retry,
and no request to the plugin's maker. A release build was run against a stand-in over HTTPS with and without CORS
headers, with the same results either way: a first start, an update, a client refused as too old and then reloaded
into the next one, no network, a manifest that never arrives, and a manifest answered with 404 and 503. Still to
check:

- On a real Android tablet and an iPad: the same list, and the frame rate of a battle.
- On Android: that the landscape lock holds, on a display that honors orientation requests and on an Android 16 large
  screen, and what the bold text setting does to the page's text.
- On an iPad: what the system's text size and bold text settings do to the page.
- On an iPad: that WebAssembly starts from the app's own origin, that the status bar is hidden, how the home
  indicator behaves, and that the landscape lock holds in iPadOS 26's resizable windows, which may ignore the
  full-screen requirement the lock relies on.
- Against a cloud environment: that the deploy uploads the manifest last and gzip-compressed, and that its Brotli
  objects download and check on a device as they do from the local stand-in.
- On an iPad: that the app's requests to the CDN go through its HTTP client as on Android. URLSession, which it uses
  there, decodes gzip and Brotli itself; this is read from Capacitor's source, not run.
- On an iPad: the live update with the CDN's Brotli objects. On iOS the client asks for them by their plain names,
  because URLSession, which the plugin downloads through, decodes them before the plugin sees them.

## Where it lives

The Capacitor project is `mobile/`, and its `bundle.py` puts the published client into it for one game server
([`publishing.md`](../publishing.md#building-the-store-app)). What the wrapper changes in the page is in
`WebClient/scripts/native-shell.ts`, the live update is in `WebClient/scripts/live-update.ts`, the "Update the app"
dialog is `WebClient/Components/StoreUpdateDialog.razor` with `WebClient/Services/StoreAppUpdate.cs`, and the live
update's manifest is written by `tools/LiveUpdate/`.

## What was considered and not chosen

- **A Trusted Web Activity**, which puts the live web app in Google Play with no bundled copy, so it has no version
  rule. It exists only on Android, and it cannot hide the status bar on an iPad, which has no equivalent.
- **One zip of the whole client per update**, which the plugin also supports. Each update would download the whole
  client, where most updates change a small part of it, and the deploy would upload the client twice.
- **CORS headers from the CDN**, which would let the web view make the requests to the CDN itself. The game cannot
  set them ([above](#what-is-different-inside-the-wrapper)).
- **Capacitor's own patch of fetch**, which sends every request of every method the page makes to another host
  through the app, XMLHttpRequest's too, through a route inside Capacitor that is not its public interface. Sending
  the page's GET fetches alone through the app, with the plugin's public call, covers what the client reads
  from the CDN with the smaller change.
- **The plugin maker's update service**, which would send each device's updates and statistics through a third party.
  The CDN already serves the client.
- **Downloading and switching copies with code of the game's own**, on Capacitor's file plugin and its web view
  setting for where the page is served from. It would do what the plugin does, with the plugin's tested handling of
  interrupted downloads, Brotli and the built-in copy left to write again.
- **Running the C# natively** in a hybrid app, which would start faster than WebAssembly. The client is built for the
  browser throughout, including the SDK's transport, and the board is a web page either way.
