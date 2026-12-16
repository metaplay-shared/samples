import type { CapacitorConfig } from '@capacitor/cli';

// The store app (docs/design/store-app.md). The app id is permanent once the app is published in a store.
//
// bundle.py sets LL_LOCAL_SERVER for a build that plays against a game server on the developer's machine, which
// answers over plain http and ws. The page itself is https, so only such a build lets it load http and ws (mixed
// content). The plain traffic itself is allowed only in a debug build, by its network security config
// (android/app/src/debug).
const localServer = process.env.LL_LOCAL_SERVER === '1';
// bundle.py syncs each platform on its own, with LL_PLATFORM set to its name, for the settings that differ between them.
const platform = process.env.LL_PLATFORM;

const config: CapacitorConfig = {
  appId: 'com.lesserlegends.game',
  appName: 'Lesser Legends',
  // The published web client with its endpoints file, written by bundle.py.
  webDir: 'www',
  server: {
    // The page is served from https://localhost on Android, a secure origin as on iOS (capacitor://localhost).
    androidScheme: 'https',
    // The page shown in place of the game when the WebView is below android.minWebViewVersion, copied into www by
    // bundle.py. Capacitor shows it as well when the game's own page fails to load, on iOS too, where the page says only
    // that the game could not start.
    errorPath: 'webview-update.html',
  },
  android: {
    allowMixedContent: localServer,
    // The oldest Android System WebView (Chrome's major version) the app starts the game in. A device below it shows
    // server.errorPath. Why the floor is here: docs/design/store-app.md#platforms.
    minWebViewVersion: 120,
  },
  plugins: {
    // Capacitor's patch of fetch and XMLHttpRequest, which would send every request of every method the page makes to
    // another host through the app, stays off. The client sends its own GET fetches to other hosts through the
    // app with this plugin (appFetch in WebClient/scripts/native-shell.ts), so the CDN need not answer the app's origin
    // with CORS headers.
    CapacitorHttp: {
      enabled: false,
    },
    // The game is full screen: the status bar and Android's navigation bar are hidden from the start. A swipe from
    // the edge shows them for a moment.
    SystemBars: {
      hidden: true,
      initialViewportFitValueHint: 'cover',
    },
    // The live update (docs/design/store-app.md). The client checks the CDN for a newer client on every start and
    // downloads it with this plugin (WebClient/scripts/live-update.ts). The plugin is used without Capgo's service:
    // nothing checks for updates by itself, and the empty URLs turn off its update checks, statistics and channels, so
    // it sends nothing anywhere but the CDN.
    CapacitorUpdater: {
      autoUpdate: false,
      updateUrl: '',
      statsUrl: '',
      channelUrl: '',
      // The client checks the app build it needs itself (minAppBuild in live-update.json). The plugin's own check
      // compares a version with the app's version name, which the client's versions, content hashes, are not.
      builtinMinimum: false,
      // The plugin goes back to the copy it ran before when a copy it switched to does not report itself started within
      // this time. index.html reports at once, so this applies only to a copy whose page runs no script.
      appReadyTimeout: 60000,
      // Seconds a download waits on the network. On Android it is how long a connection may go without data before it
      // counts as lost, so a dropped network fails the download, which is tried again, within this time. On iOS it also
      // caps the whole download of each file, which then starts over from nothing: 65 seconds (this and 5) carries
      // about 2 MB on a 2G connection (30 kB/s) to itself, where the largest file, a .NET assembly, is 0.7 MB.
      responseTimeout: platform === 'android' ? 15 : 60,
      // A new build of the app from the store starts from the client it carries, and drops the downloaded ones. This is
      // the plugin's default, set here because the live update depends on it.
      resetWhenUpdate: true,
      // Downloads go through OkHttp, which leaves the CDN's Brotli bytes as they are for the plugin to decode. Android's
      // HttpEngine, which the plugin uses for HTTP/3, could decode them first, and the plugin would then fail to.
      http3: false,
      // A local build fetches from a plain-http stand-in for the CDN.
      httpsOnly: !localServer,
    },
  },
};

export default config;
