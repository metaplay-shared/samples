# Publishing the web client

How the published client differs from the one the dev server runs, how it is deployed to the cloud, how to open it
from another machine or install it as an app, and how the store app is built.
[`AGENTS.md`](../AGENTS.md#deploying) says when to deploy and what a first deployment needs.

## The published client

`dotnet publish WebClient -c Release` produces the client that players get.

- **It is IL-trimmed in full mode** (`WebClient/WebClient.csproj`), which `dotnet build` and the dev server are
  not. The assemblies whose members are reached only through reflection are kept whole as `<TrimmerRootAssembly>`
  entries. Add an entry for a new assembly the client reaches by reflection. `python3 run_e2e.py --trimmed` tests
  the trimmed client.
- **No build ships ICU data.** `<InvariantGlobalization>` applies to all of them, so culture-sensitive formatting
  uses the invariant culture. A game that formats for the player's locale removes it.
- **Serving needs a publish.** A plain `dotnet build` does not produce a self-contained `wwwroot`: `index.html` and
  the static assets are resolved through a manifest, not copied. A Blazor WebAssembly app cannot be opened from
  `file://`, so serve the published `wwwroot` over HTTP.

## Deploying to the cloud

The game server and the web client deploy separately: the server image does not contain the client.

```bash
metaplay build image
metaplay deploy server <environment> <image>

metaplay deploy botclient <environment> <image tag>   # the bots, from the server's image

rm -rf WebClient/bin/Release/net10.0-browser/publish   # a publish never deletes files
dotnet publish WebClient -c Release
metaplay deploy webclient <environment>
metaplay deploy webclient <environment> --dry-run   # what would be uploaded, with which headers
```

**The bots in the cloud** are one pod of nine, playing as `serve.py`'s do: one always waits in the co-op queue for a
player. `Backend/Deployments/quickly-botclients.yaml`, the Develop environment's `botclientValuesFile` in
`metaplay-project.yaml`, sets them up:

- **The number of bots** is the chart's `botsPerPod`. The chart passes it to the bots as `Bot:MaxBots`, in an options
  file it loads after the bots' own, so a `MaxBots` in `Backend/BotClient/Config` does not reach the cloud.
- **The session length** is the bots' own: a bot ends its session after about `BotPlay:SessionLength`, once its
  battle is over and it is out of the co-op queue, so it never leaves a partner mid-battle. The SDK's
  `Bot:ExpectedSessionDuration` ends a session wherever the bot is, so `Options.base.yaml` sets it to a week, as a
  backstop. The values file clears the chart's `botSessionDuration`, which the CLI sets to 20 seconds and which would
  override that week.
- **How they play** is `Backend/BotClient/Config/Options.cloud.yaml`, which the values file loads over
  `Options.base.yaml`. It is in the server image, so a change to it takes an image build and a deploy of the bots.

`metaplay deploy webclient` uploads the published client to the environment's CDN and prints the URL it is served
at. The `webClients` entry in `metaplay-project.yaml` says what is uploaded, with the SDK's `blazor` preset
(`MetaplaySDK/WebClientPresets/blazor.yaml`). A player gets a new build on their next page load, and the store app
on its next start.

- **A clean publish directory.** A publish never deletes files, so a file removed from `wwwroot`, or one whose
  name changed with its content hash, would otherwise stay in the publish directory and be uploaded.
- **Encoding.** The CDN cannot pick an encoding per request, so the preset uploads the Brotli copy the publish
  writes next to each compressible file, under the file's own name. The endpoints file has no compressed copy
  (`CompressionExcludePatterns` in `WebClient.csproj`): the one in `wwwroot` is the empty one for a local server,
  and the deploy writes the real one in its place.
- **Cache headers.** Files whose name carries a content hash are cached forever: the framework files, and the
  board's art by a rule of the game's own in `metaplay-project.yaml`. Everything else is revalidated on each load
  (`no-cache`), including `dotnet.js`, which holds the boot manifest that names the other framework files, so a new
  deploy is picked up on the next load.
- **Upload order.** A file goes up after the files it names, so a page loaded during a deploy finds them.
- **The store app's live update manifest.** Every publish writes `live-update.json` into its `wwwroot`, which names
  the client's version and files (the `WriteLiveUpdateManifest` target, `tools/LiveUpdate/LiveUpdateManifest.cs`).
  A build does not write it. It is uploaded last of all, so it never names a file not yet uploaded, and it is the
  one file uploaded gzip-compressed: the store app reads it with its own HTTP client, which on Android decodes gzip
  only ([`design/store-app.md`](design/store-app.md#live-update)).
- **The board's packs** (`*.bin`) get Brotli copies because `WebClient.csproj` adds them to
  `CompressionIncludePatterns`.
- **Routes.** The CDN serves files only, with no fallback to `index.html` for a client-side route, so the client
  reloads at the app root (`StartPage.Reload`, [`web-client.md`](web-client.md#the-start-query)).

## How the client finds its game server

The SDK decides with no code in the client, and `WebClient.Tests/CloudHostingTests.cs` tests it in the browser:

- `?offline` runs with no server ([offline mode](web-client.md#offline-mode)).
- The client reads `metaplay-endpoints.json` next to `index.html`, which `index.html` starts fetching before .NET
  starts. The deploy writes it with the game server's address and the CDN's, as far as the environment reports
  them, in place of the empty one in `WebClient/wwwroot/`. A file with content is used on any page host.
- A page served from `localhost` or an IP address, with the empty file, connects to the game server on the page's
  host, such as one started with `metaplay dev server`. `?wsPort=` and `?cdnPort=` point it at other ports.

For what the file leaves out, the client uses the SDK's defaults.

## Running over the LAN

To open the client on another machine on the same network, such as a phone:

1. Start the game server (`metaplay dev server`). It exposes the client WebSocket on port **9380**.
2. Start the client's dev server (`dotnet run` or `dotnet watch`). It binds to `0.0.0.0:5290`
   (`WebClient/Properties/launchSettings.json`), all interfaces.
3. Open `http://<dev machine's LAN address>:5290` on the other machine. `ipconfig` (Windows) or
   `ipconfig getifaddr en0` (macOS) shows the address.

The page is served from an IP address, so the client connects to the game server on that address, not to the other
machine's own `localhost`.

**Windows Firewall** must allow inbound TCP on both ports. Allow them from an administrator PowerShell, with
`Private` for a network classified Private, and `Public` too for a Public one:

```powershell
New-NetFirewallRule -DisplayName "Metaplay WebClient dev (5290)" -Direction Inbound -Protocol TCP -LocalPort 5290 -Action Allow -Profile Private
New-NetFirewallRule -DisplayName "Metaplay game server WS (9380)" -Direction Inbound -Protocol TCP -LocalPort 9380 -Action Allow -Profile Private
```

## Installing as an app

What the installed web app is, and why it has no service worker, is in
[`design/installed-web-app.md`](design/installed-web-app.md). For development:

- **Installing needs a secure origin:** `localhost` or HTTPS. A LAN address over HTTP is not one, so to try it on a
  tablet, deploy to a cloud environment.
- **The icons** are in `WebClient/wwwroot/icons/`. The maskable ones keep the emblem inside the safe zone that
  launchers keep when they crop an icon. The home-screen icons must be fully opaque, since iOS puts transparent areas
  on black. `index.html` and the manifest reference them by absolute paths (`/icons/...`), so a client-side route
  does not resolve them to the app page, which iOS would show as a letter tile.
- **Restart the dev server after adding or changing a file in `wwwroot`.** A running one does not serve new files.
- **iOS keeps the icon from when the app was added.** To see a new icon, remove the app and add it again.

## Building the store app

What the store app is, and why, is in [`design/store-app.md`](design/store-app.md). It is a Capacitor project in
`mobile/`, with its own `package.json`. `mobile/bundle.py` puts the published client into the Android and iOS
projects; Gradle builds the Android app and Xcode the iOS app.

**What it needs:** Node.js and `npm install` in `mobile/`, a JDK and the Android SDK platform that
`mobile/android/variables.gradle` compiles against for Android (`JAVA_HOME` and `ANDROID_HOME` set), and a Mac with
Xcode for iOS. The iOS project uses Swift Package Manager.

```bash
cd mobile && npm install && cd ..                  # once, and after pulling changes to mobile/package.json

# The app for a cloud environment: the endpoints file a web client deploy wrote to the environment's CDN. The app
# checks the same place for a newer client on every start. `metaplay deploy webclient <environment>` prints the URL.
python3 mobile/bundle.py --endpoints https://<environment>-assets.<domain>/metaplay-endpoints.json

# The app for a game server on this machine, as the Android emulator reaches it (10.0.2.2). Give the ports of the
# stack: the defaults are metaplay dev server's, and run_e2e.py --serve prints its own (wsPort, cdnPort).
python3 mobile/bundle.py --local --ws-port <wsPort> --cdn-port <cdnPort>
python3 mobile/bundle.py --local 192.168.x.x       # the same from a real device on the LAN

cd mobile/android && ./gradlew assembleDebug       # app/build/outputs/apk/debug/app-debug.apk
adb install -r app/build/outputs/apk/debug/app-debug.apk
./gradlew --stop                                   # Gradle leaves a daemon running
```

**What `bundle.py` does.** It publishes the client as the CDN deploy does, but without the compressed copies,
because the app's web view serves the files itself and needs the plain ones, and into a folder of its own, so it
never replaces the publish the CDN deploy uploads. The app carries the publish's live update manifest, by which it
knows the version it carries, and the hash of each file, so that an update copies those files instead of downloading
them. `bundle.py --help` lists its options.

- **A build belongs to one game server.** The app carries the endpoints file, so an app bundled for one environment
  never reaches another. A client it downloads keeps the app's endpoints file.
- **The app updates its client from where `--update-url` says**, by default the directory of the `--endpoints`
  URL. A bundle from an endpoints file on disk, or with `--local` and no `--update-url`, never updates its client.
  A bundle for an environment refuses an update URL over plain http.
- **Only a debug build bundled with `--local` reaches a server over plain http and ws.** The Android debug build
  allows plain traffic with its own network security config (`mobile/android/app/src/debug/`), which a release
  build does not have. `--local` sets `LL_LOCAL_SERVER`, which `capacitor.config.ts` reads to let the https page
  load http and ws. A bundle for an environment refuses an endpoints file that turns TLS off.
- **The app's version** is `VERSION_NAME` and `BUILD_NUMBER` at the top of `bundle.py`, which writes them into both
  native projects. A store takes an upload only with a higher build number than the last.
- **The app id and name** are in `mobile/capacitor.config.ts`. Capacitor copied them into the native projects when
  it generated them: the Android `applicationId` and package, and the iOS bundle id. Changing them means changing
  those too. The id is permanent once the app is in a store.
- **The supported Android and WebView versions** ([`design/store-app.md`](design/store-app.md#platforms)) are
  `minSdkVersion` in `mobile/android/variables.gradle` and `android.minWebViewVersion` in
  `mobile/capacitor.config.ts`. The page shown below the WebView version is `mobile/webview-update.html`, which
  `bundle.py` copies into `www` and `server.errorPath` names.
- **The App Store link** for the update dialog is made from `APP_STORE_ID` in `bundle.py`, a placeholder until the
  App Store assigns the app's id. The Google Play link is made from the app id. A bundle for an environment warns
  while the id is the placeholder; an Android-only release can ignore it.
- **Debugging.** A debug build's web view shows up in `chrome://inspect`, or over `adb forward` to its
  `webview_devtools_remote_<pid>` socket for the DevTools protocol.

### The icons and splash screens

They are generated from `mobile/assets/`. The splash is the web client's splash art extended to a square with the
title on it. There is no `splash-dark.png`: the app shows the same splash by day and by night.

```bash
cd mobile && npx capacitor-assets generate --android --ios
(cd android/app/src/main/res && rm -rf mipmap-*/ic_launcher.png mipmap-*/ic_launcher_round.png drawable-port-* *-ldpi \
    && mv mipmap-anydpi-v26/* mipmap-anydpi/ && rmdir mipmap-anydpi-v26)
for f in android/app/src/main/res/{drawable*/splash,mipmap-*/ic_launcher_background}.png ios/App/App/Assets.xcassets/*/*.png; do
    magick "$f" -dither FloydSteinberg -colors 256 "PNG8:$f"
done
```

The second command removes what the generator writes and the app does not use: legacy icons and `ldpi` art, which
no Android 12 device needs, and portrait splash screens, which the landscape app never shows. The third reduces
the opaque pictures to 256 colors, because the generator writes full-color PNGs many times the size the art needs.
The icon's foreground keeps full color: ImageMagick's 256-color PNG keeps only fully clear and fully solid pixels,
which would leave the badge's edge stair-stepped.

### The Android emulator under WSL2

Create a tablet device with `avdmanager` (`-d pixel_tablet` with an API 35 `google_apis` x86_64 image works) and
run it headless with the GPU: `GALLIUM_DRIVER=d3d12 emulator -avd <name> -no-window -no-audio -gpu host`. Without
`GALLIUM_DRIVER`, `-gpu host` fails to start, and software rendering (`swiftshader`) freezes the board. `/dev/kvm`
must be accessible. Stop it with `adb emu kill`. The Pixel Tablet device ignores apps' orientation requests
(`adb shell wm get-ignore-orientation-request`), so the app shows in a landscape box when the emulator is upright.

### Trying the live update

Serve a publish the way the CDN does, and bundle the app with `--update-url` pointing at it:

```bash
rm -rf WebClient/bin/Release/net10.0-browser/publish
dotnet publish WebClient -c Release
python3 mobile/serve_cdn.py --port 8790            # serves that publish; leave it running
python3 mobile/bundle.py --local --ws-port <wsPort> --cdn-port <cdnPort> --update-url http://10.0.2.2:8790/
```

The app and the served publish are the same client, so the app starts the one it carries. Publish again with a
visible change: the app downloads the change at its next start. Watch it in the plugin's log:
`adb logcat | grep CapgoUpdater`.

- **`mobile/serve_cdn.py` stands in for the CDN.** It serves each file's Brotli copy under the plain name with
  `Content-Encoding: br`, and the manifest's gzip copy with `Content-Encoding: gzip`, which the app depends on.
  `python3 run_e2e.py --serve-static` picks an encoding by request, and does not stand in for the CDN here.
- **It sends no CORS headers** unless given `--cors`, since the app must work without them
  ([`design/store-app.md`](design/store-app.md#what-is-different-inside-the-wrapper)).
- **Uninstall the app before installing a new bundle** (`adb uninstall com.lesserlegends.game`). An install over
  the app keeps the client it downloaded, with the game server it was bundled for, while the build number stays the
  same.

### The version rule

Why the rule is what it is, is in [`design/store-app.md`](design/store-app.md#the-version-rule).

**Build a store app from the web client that is deployed**, or deploy that client first. The app runs the deployed
client whenever it differs from the one it carries, with no notion of which is newer, so an app bundled ahead of
the deploy goes back to the deployed client at its first start.

**A client that needs a newer app build** is released in two steps:

1. Raise `BUILD_NUMBER` in `mobile/bundle.py`, build the app, and submit it to the stores. Keep the client working
   in the older app builds until the new one is released.
2. Once players have had time to update, raise `LiveUpdateMinAppBuild` in `WebClient/WebClient.csproj` to that
   build number and deploy the web client. An app below it no longer downloads the client, and shows "Update the
   app".

**A change of shared logic** follows the SDK's [logic
versions](https://docs.metaplay.io/feature-cookbooks/game-updates-and-versioning/logic-versions.html) as for a
browser: `clientLogicVersion` and `supportedLogicVersions` in `SharedCode/GlobalOptions.cs`, and the active logic
version range in the LiveOps Dashboard. An app that has not restarted since the deploy runs the older client, and
is refused once the server stops playing its version; the connection dialog's Reload then updates it. An app that
does not update itself, a local build, one bundled from an endpoints file on disk or one whose CDN has no manifest,
is sent to the store instead.
