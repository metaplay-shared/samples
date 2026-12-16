// The store app's live update (docs/design/store-app.md, Live update). native-shell.js runs it inside the app only,
// before Blazor starts, while the page shows its loading spinner.
//
// Every publish of the web client writes live-update.json (tools/LiveUpdate/LiveUpdateManifest.cs), and the deploy
// uploads it next to the client on the CDN: the client's version, the oldest app build that can run it, and every file
// with its SHA-256. The app's own copy carries the same file, from the publish mobile/bundle.py made. On every start
// this module fetches the CDN's, and if its version is not the one running, has the updater plugin
// (@capgo/capacitor-updater, used without Capgo's service) download the files that differ from those the
// app already has, verify them and switch to them. The page then reloads from the new copy, at the same origin, so the
// game's storage, and the guest in it, stay as they were.

import {
  BROKEN_KEY,
  type Plugin,
  type PluginOf,
  UPDATE_EXPECTED_KEY,
  openStore,
} from './native-shell.js';

/** A file of the deployed client, as the manifest lists it (LiveUpdateManifest.cs). */
interface ManifestFile {
  path: string;
  sha256: string;
  size: number;
  /** The size of the Brotli copy the CDN serves, for a file it serves compressed. */
  br?: number;
}

/** live-update.json. */
interface Manifest {
  format: number;
  version: string;
  minAppBuild: number;
  files: ManifestFile[];
}

/** A file as the updater downloads it (entry). */
interface Entry {
  file_name: string;
  file_hash: string;
  download_url: string;
}

/** A copy of the client the updater has, as it lists them. */
interface Bundle {
  id: string;
  version: string;
  status: string;
}

/** How long the start waits for the CDN's manifest before starting the copy the app has. */
const CHECK_TIMEOUT_MS = 5000;
/**
 * How long it waits after the server refused the copy the app runs as too old (expectUpdate in native-shell.js), when
 * starting that copy again would only be refused again.
 */
const EXPECTED_CHECK_TIMEOUT_MS = 30000;
/**
 * Set in sessionStorage to the version the app switches to, just before the switch reloads the page. The start in the
 * new copy then starts it without reading the manifest it read a moment before. A cold start of the app begins with an
 * empty sessionStorage, so it always reads the manifest.
 */
const SWITCHED_KEY = 'live-update-switched';
/**
 * The waits before each further try of a failed download. The plugin itself tries each file three times, resuming
 * where a lost connection stopped it, and a further try fetches only the files no try has downloaded and verified yet.
 * A further try reads the manifest again first: a deploy replaces files before it replaces the manifest, so files
 * downloaded while it runs fail the hashes of the manifest read before.
 * The plugin reports every failed download with the same message, whether the connection was lost or a file did not
 * match its hash, so every failure is tried again before it is shown.
 */
const RETRY_DELAYS_MS = [1000, 3000, 6000];
const MANIFEST = 'live-update.json';
const MANIFEST_FORMAT = 1;
/**
 * The files each app carries for itself, which every copy takes from the app's own (AppFiles in
 * tools/LiveUpdate/LiveUpdateManifest.cs): its game server, its App Store id and update URL, and the page the app shows
 * in place of the game (server.errorPath in mobile/capacitor.config.ts), which is served from the copy running.
 */
const APP_FILES = ['metaplay-endpoints.json', 'app-info.json', 'webview-update.html'];

/**
 * Bring the app's client up to date before it starts. Resolves when the copy the app runs is the one to start, to
 * 'off' in an app built with no update URL or when the CDN has no manifest to give, and 'on' otherwise. When it
 * switches to a new copy, the page reloads and this never resolves. Nor does it when the deployed client needs a newer
 * build of the app, which is shown with a way to the store, or when a download fails, which is shown with a Retry: the
 * app does not start an older client than the deployed one it knows of.
 */
export async function liveUpdate(plugin: PluginOf): Promise<'on' | 'off'> {
  // An app built with no update URL runs the client it carries.
  const appInfo = (await fetchJson('app-info.json').catch(() => ({}))) as {
    liveUpdateUrl?: string;
  };
  if (!appInfo.liveUpdateUrl) return 'off';
  const base = new URL(appInfo.liveUpdateUrl);
  const updater = plugin('CapacitorUpdater');
  // What the app runs, read while the CDN's manifest is on its way. A start that returns before it needs this ignores
  // its failure.
  const local: Promise<[{ build: string }, string | undefined]> = Promise.all([
    plugin('App').getInfo(),
    runningVersion(updater),
  ]);
  local.catch(() => {});

  const switchedTo = sessionStorage.getItem(SWITCHED_KEY);
  sessionStorage.removeItem(SWITCHED_KEY);
  if (switchedTo !== null) {
    const [, running] = await local.catch(() => []);
    if (running === switchedTo) return 'on';
  }

  const expected = sessionStorage.getItem(UPDATE_EXPECTED_KEY) !== null;
  sessionStorage.removeItem(UPDATE_EXPECTED_KEY);
  let latest: Manifest;
  try {
    latest = (await fetchManifest(
      base,
      expected ? EXPECTED_CHECK_TIMEOUT_MS : CHECK_TIMEOUT_MS,
    )) as Manifest;
  } catch (error: any) {
    // No network, a timeout or no manifest deployed: the copy the app has starts. Without a network, or with a CDN that
    // fails for a while (a 5xx status, 408 or 429), a reload may find the manifest, so 'on'. A CDN that answers with
    // another error status has no manifest this app can update from, and a client the server refuses as too old is
    // then sent to the store, so 'off'.
    console.warn('[live-update] no manifest:', error);
    const status: number | undefined = error.status;
    return status === undefined || status >= 500 || status === 408 || status === 429 ? 'on' : 'off';
  }
  // A manifest of a newer format is one only a newer build of the app can read.
  if (Number.isInteger(latest?.format) && latest.format > MANIFEST_FORMAT) return appTooOld();
  if (!isValidManifest(latest))
    return failed(new Error(`invalid manifest: ${JSON.stringify(latest).slice(0, 200)}`));

  let appBuild: number, running: string | undefined;
  try {
    const [{ build }, version] = await local;
    appBuild = Number(build);
    running = version;
  } catch (error) {
    return failed(error);
  }
  // A build number that is not a number counts as too old.
  if (!(appBuild >= latest.minAppBuild)) return appTooOld();
  if (latest.version === running) return 'on';
  if (latest.version === sessionStorage.getItem(BROKEN_KEY)) {
    console.warn(
      `[live-update] ${latest.version} could not run its check here; starting the built-in copy`,
    );
    return 'on';
  }

  try {
    const bundle = await download(updater, latest, base, appBuild);
    sessionStorage.setItem(SWITCHED_KEY, bundle.version);
    // Reloads the page from the new copy.
    await updater.set({ id: bundle.id });
  } catch (error) {
    sessionStorage.removeItem(SWITCHED_KEY);
    return failed(error);
  }
  return new Promise(() => {});
}

/** The version of the copy running: the built-in one's from its manifest, a downloaded one's as it was downloaded. */
async function runningVersion(updater: Plugin): Promise<string | undefined> {
  const { bundle } = await updater.current();
  if (bundle.id !== 'builtin') return bundle.version;
  return ((await fetchJson(MANIFEST).catch(() => ({}))) as { version?: string }).version;
}

function isValidManifest(manifest: any): manifest is Manifest {
  return (
    manifest?.format === MANIFEST_FORMAT &&
    typeof manifest.version === 'string' &&
    Number.isInteger(manifest.minAppBuild) &&
    Array.isArray(manifest.files) &&
    manifest.files.every(
      (f: any) =>
        typeof f.path === 'string' && /^[0-9a-f]{64}$/.test(f.sha256) && Number.isInteger(f.size),
    )
  );
}

/**
 * The copy of the manifest's client, downloaded, or one downloaded before and not yet started. A further try downloads
 * the client of the manifest as the CDN gives it then, if this app build can run it. Each try shows the bytes it has
 * still to download.
 */
async function download(
  updater: Plugin,
  latest: Manifest,
  base: URL,
  appBuild: number,
): Promise<Bundle> {
  const { bundles } = (await updater.list()) as { bundles: Bundle[] };
  const ready = bundles.find(
    (b) => b.version === latest.version && (b.status === 'success' || b.status === 'pending'),
  );
  if (ready) return ready;
  const appFiles = await appFileEntries(base);
  for (let attempt = 0; ; attempt++) {
    try {
      const files = latest.files.map((f) => ({ entry: entry(f, base), bytes: f.br ?? f.size }));
      const manifest = [...files.map((f) => f.entry), ...appFiles];
      showStatus(
        await updateStatus(
          updater,
          manifest,
          new Map(files.map((f) => [f.entry.file_name, f.bytes])),
        ),
      );
      return await updater.download({
        url: new URL(MANIFEST, base).href,
        version: latest.version,
        manifest,
      });
    } catch (error) {
      if (attempt >= RETRY_DELAYS_MS.length) throw error;
      console.warn(
        `[live-update] download failed, trying again in ${RETRY_DELAYS_MS[attempt]} ms:`,
        error,
      );
      await new Promise((resolve) => setTimeout(resolve, RETRY_DELAYS_MS[attempt]));
      const again: unknown = await fetchManifest(base, CHECK_TIMEOUT_MS).catch(() => null);
      if (isValidManifest(again) && again.minAppBuild <= appBuild) latest = again;
    }
  }
}

/**
 * The CDN's manifest, read past any cache, or an error when it does not arrive within timeoutMs. The app reads it itself,
 * not the web view (appFetch in native-shell.js), and gives up on the connection after timeoutMs too.
 */
function fetchManifest(base: URL, timeoutMs: number) {
  const init: RequestInit & { timeoutMs: number } = {
    cache: 'no-store',
    signal: timeoutSignal(timeoutMs),
    timeoutMs,
  };
  return fetchJson(new URL(MANIFEST, base), init);
}

/**
 * Whether the updater gets the CDN's Brotli bytes as they are, and must decode them itself. On Android it downloads
 * through OkHttp, which leaves them (http3: false in capacitor.config.ts). On iOS it downloads through URLSession, which
 * decodes a response sent with Content-Encoding br before the updater sees it.
 */
const decodesBrotliItself = window.Capacitor?.getPlatform?.() === 'android';

/**
 * A file as the updater downloads it. One the CDN serves Brotli-compressed is named with .br where the updater must
 * decode it, and is stored under its own name. The SHA-256 is of the plain file either way. A file the app already has
 * with that hash, built in or downloaded before, is copied instead of downloaded.
 */
function entry(file: ManifestFile, base: URL): Entry {
  return {
    file_name: file.br !== undefined && decodesBrotliItself ? `${file.path}.br` : file.path,
    file_hash: file.sha256,
    download_url: new URL(file.path, base).href,
  };
}

/**
 * The line shown while the update downloads, with the bytes the CDN sends for the files the app has neither built in
 * nor downloaded before (the size of the Brotli copy, for a file the CDN serves compressed). The plugin finds those
 * files on the device, without the network. The app's own files are always on the device. Without the size when the
 * plugin cannot tell.
 */
async function updateStatus(updater: Plugin, manifest: Entry[], bytes: Map<string, number>) {
  try {
    const { missing } = (await updater.getMissingBundleFiles({ manifest })) as { missing: Entry[] };
    const total = missing.reduce((sum, e) => sum + (bytes.get(e.file_name) ?? 0), 0);
    return total > 0
      ? `Loading update, ${Math.max(total / 1e6, 0.1).toFixed(1)} MB`
      : 'Loading update';
  } catch (error) {
    console.warn("[live-update] could not tell the update's size:", error);
    return 'Loading update';
  }
}

/** The app's own files, by their hash in the running copy, which the updater finds in the app's built-in copy. */
async function appFileEntries(base: URL): Promise<Entry[]> {
  return Promise.all(
    APP_FILES.map(async (path) => {
      const response = await fetch(path, { cache: 'no-store' });
      if (!response.ok) throw new Error(`${path}: HTTP ${response.status}`);
      const bytes = await response.arrayBuffer();
      const hash = [...new Uint8Array(await crypto.subtle.digest('SHA-256', bytes))]
        .map((b) => b.toString(16).padStart(2, '0'))
        .join('');
      return { file_name: path, file_hash: hash, download_url: new URL(path, base).href };
    }),
  );
}

/** The JSON at url. An error status throws an error with the status in its status property. */
async function fetchJson(url: string | URL, options?: RequestInit): Promise<unknown> {
  const response = await fetch(url, options);
  if (!response.ok)
    throw Object.assign(new Error(`${url}: HTTP ${response.status}`), { status: response.status });
  return response.json();
}

/** A signal that aborts after ms, for a web view that has no AbortSignal.timeout (Chromium before 103, Safari before 16). */
function timeoutSignal(ms: number) {
  if (AbortSignal.timeout) return AbortSignal.timeout(ms);
  const controller = new AbortController();
  setTimeout(
    () => controller.abort(new DOMException('The manifest did not arrive in time', 'TimeoutError')),
    ms,
  );
  return controller.signal;
}

/** The line under the loading spinner, which the page shows until Blazor replaces it. */
function showStatus(text: string) {
  const status = document.querySelector('#app .mp-startup__text');
  if (status) status.textContent = text;
}

/**
 * Show that the deployed client needs a newer build of the app, with a way to the store. Never resolves. The words are
 * those of the game's dialog for a client the server refuses (Components/StoreUpdateDialog.razor).
 */
function appTooOld(): Promise<never> {
  console.warn('[live-update] the deployed client needs a newer build of the app');
  return showInPlaceOfSpinner(
    'update-app',
    'Update the app',
    'The game has been updated, and this version of the app can no longer play it. Update the app to keep playing.',
    'Update',
    () =>
      openStore().catch((error) => console.error('[live-update] could not open the store:', error)),
  );
}

/** Show a failed update with a Retry, which starts the page again, and with it the check. Never resolves. */
function failed(error: unknown): Promise<never> {
  console.error('[live-update] update failed:', error);
  return showInPlaceOfSpinner(
    'live-update-failed',
    'The game could not be loaded',
    'The latest version of the game could not be downloaded. Check your connection, then try again. ' +
      'Your progress is kept.',
    'Retry',
    () => location.reload(),
  );
}

/**
 * Replace the page's loading spinner with a dialog in the comic print (.ll-modal in app.css), with a title, a text and
 * one gold button, as an alert. Never resolves.
 */
function showInPlaceOfSpinner(
  testId: string,
  title: string,
  text: string,
  label: string,
  onclick: () => void,
): Promise<never> {
  const startup = document.querySelector<HTMLElement>('#app .mp-startup');
  if (startup) {
    startup.setAttribute('role', 'alert');
    startup.dataset.testid = testId;
    const panel = Object.assign(document.createElement('div'), { className: 'll-modal' });
    panel.append(
      Object.assign(document.createElement('h2'), { textContent: title }),
      Object.assign(document.createElement('p'), { textContent: text }),
      Object.assign(document.createElement('button'), {
        type: 'button',
        className: 'll-btn ll-btn--gold',
        textContent: label,
        onclick,
      }),
    );
    startup.replaceChildren(panel);
  }
  return new Promise(() => {});
}
