// What the store app's wrapper changes (docs/design/store-app.md). The same client runs in a browser and in the
// wrapper, and this module does nothing in a browser. index.html and pwa-install.js load it before Blazor starts, and
// StoreAppUpdate.cs imports the same URL, which gives it this module. Inside the wrapper, index.html starts Blazor once
// beforeStart is done.
//
// Inside the wrapper, Capacitor puts its bridge on window.Capacitor before the page's scripts run. The native plugins
// are reached through it, with no JavaScript package: the scripts are built one file each, with no packages in them.

/** A native plugin of the app's, reached through Capacitor's bridge. Each plugin's calls are its own. */
export type Plugin = any;
/** Looks up a plugin of the app's by name (plugin()). */
export type PluginOf = (name: string) => Plugin;

/** Capacitor's bridge, which the wrapper puts on window.Capacitor. */
interface Capacitor {
  isNativePlatform?: () => boolean;
  getPlatform(): string;
  Plugins?: Record<string, Plugin>;
}

declare global {
  interface Window {
    Capacitor?: Capacitor;
  }
}

/** fetch's options, with how long the app's request waits (nativeFetch). */
type AppRequestInit = RequestInit & { timeoutMs?: number };

/** Set in sessionStorage, which a reload keeps, while the next start expects a newer client (live-update.js reads it). */
export const UPDATE_EXPECTED_KEY = 'live-update-expected';
/**
 * Set in sessionStorage to the version of a downloaded copy whose check failed, as the app goes back to the built-in
 * copy. Until the app is started again, the built-in copy starts in place of switching to that version (live-update.js).
 */
export const BROKEN_KEY = 'live-update-broken';

const capacitor = window.Capacitor;
const native = capacitor?.isNativePlatform?.() === true;
const android = native && capacitor?.getPlatform() === 'android';

// A plugin of the app's, or undefined when the app was built without it. Capacitor's bridge lists the plugins it was built
// with; it has no registerPlugin, which only its JavaScript package adds.
function plugin(name: string): Plugin {
  return capacitor?.Plugins?.[name];
}

/** The web view's own fetch. */
const webFetch = window.fetch.bind(window);

if (native) {
  // Listening takes Android's back button from the system, which would otherwise close the app.
  plugin('App')?.addListener('backButton', onBack);
  if (plugin('CapacitorHttp')) window.fetch = appFetch as typeof fetch;
}

/**
 * The page's fetch inside the app: a GET request over http or https to another host is made by the app rather than the
 * web view (nativeFetch). The page's origin is the app's own, https://localhost on Android and capacitor://localhost on
 * iOS, so the requests to the CDN, the live update's manifest, the SDK's connection check and the game config, are
 * cross-origin in the web view, and fail unless the CDN answers with CORS headers, which it may not
 * (docs/design/store-app.md). The client's own files, data: and blob: URLs, any other method, and the WebSocket to the
 * game server are the web view's. Capacitor's own patch of fetch, which also takes XMLHttpRequest and every other
 * method, stays off (CapacitorHttp in mobile/capacitor.config.ts).
 */
function appFetch(input: RequestInfo | URL, init?: AppRequestInit) {
  const method = (init?.method ?? (input instanceof Request ? input.method : 'GET')).toUpperCase();
  let url: URL;
  try {
    url = new URL(input instanceof Request ? input.url : String(input), document.baseURI);
  } catch {
    return webFetch(input, init);
  }
  const otherHost =
    (url.protocol === 'https:' || url.protocol === 'http:') && url.origin !== location.origin;
  return otherHost && method === 'GET' ? nativeFetch(input, init) : webFetch(input, init);
}

/** Statuses whose response has no body, for which the Response constructor refuses one. */
const NO_BODY_STATUSES = [101, 204, 205, 304];

/** How long the app's request waits for the connection, and for each read, when init.timeoutMs does not say. */
const DEFAULT_TIMEOUT_MS = 30_000;

/**
 * A GET request made by the app rather than by the web view, answered as fetch answers it. The app's request is not
 * cross-origin, so it needs no CORS headers from the host, and it bypasses the web view's HTTP cache. It goes through
 * Capacitor's HTTP plugin, which is part of every Capacitor app: HttpURLConnection on Android, URLSession on iOS.
 *
 * init.timeoutMs, which fetch does not know, bounds the wait for the connection and for each read (by default
 * DEFAULT_TIMEOUT_MS). init.signal ends the wait, though not a request already sent. init.cache 'no-store' or
 * 'no-cache' asks caches on the way to revalidate (Cache-Control: no-cache). Rejects with a TypeError, as fetch does,
 * when the request fails, and when the answer comes in an encoding the platform did not decode: HttpURLConnection
 * decodes gzip only, so a file the app reads must not be served Brotli-compressed (the live update's manifest is
 * gzip-compressed for this, metaplay-project.yaml).
 */
function nativeFetch(input: RequestInfo | URL, init: AppRequestInit = {}): Promise<Response> {
  const request = new Request(input, init);
  const { signal } = request;
  const aborted = () => signal.reason ?? new DOMException('The request was aborted', 'AbortError');
  if (signal.aborted) return Promise.reject(aborted());
  const headers: Record<string, string> = Object.fromEntries(request.headers);
  if (
    (request.cache === 'no-store' || request.cache === 'no-cache') &&
    !request.headers.has('Cache-Control')
  ) {
    headers['Cache-Control'] = 'no-cache';
  }
  const timeout = init.timeoutMs ?? DEFAULT_TIMEOUT_MS;
  const answer = plugin('CapacitorHttp')
    .request({
      url: request.url,
      method: request.method,
      headers,
      responseType: 'arraybuffer',
      connectTimeout: timeout,
      readTimeout: timeout,
    })
    .then(
      (response: NativeAnswer) => toResponse(request, response),
      (error: any) => {
        throw new TypeError(`${request.url}: ${error?.message ?? error}`);
      },
    );
  return new Promise<Response>((resolve, reject) => {
    const abort = () => reject(aborted());
    signal.addEventListener('abort', abort, { once: true });
    answer.then(resolve, reject).finally(() => signal.removeEventListener('abort', abort));
  });
}

/**
 * The plugin's answer as a Response. The plugin gives a body sent as JSON already parsed, an error status's body as
 * text on Android, and any other body in base64. The body is decoded, so the answer drops Content-Encoding and
 * Content-Length. A JSON body is serialized again, so it reads as the same JSON, though not as the same bytes, and on iOS
 * one that does not parse comes as the parser's error text. Nothing the client reads as JSON from another host needs
 * more: the live update's manifest is parsed, and the SDK's from the CDN, the connection check and
 * the game config, are not JSON.
 */
/** The HTTP plugin's answer. */
interface NativeAnswer {
  status: number;
  headers?: Record<string, unknown>;
  data: unknown;
}

function toResponse(request: Request, { status, headers: answered, data }: NativeAnswer) {
  if (!(status >= 200 && status <= 599))
    throw new TypeError(`${request.url}: no HTTP status (${status})`);
  const headers = new Headers();
  let encoding: string | null = null;
  for (const [name, value] of Object.entries(answered ?? {})) {
    const lower = name.toLowerCase();
    if (lower === 'content-encoding') encoding = String(value).toLowerCase();
    if (lower === 'content-encoding' || lower === 'content-length') continue;
    try {
      headers.append(name, String(value));
    } catch {
      // A header the Response cannot carry, such as the status line, which Android lists with no name.
    }
  }
  if (encoding && encoding !== 'identity' && android) {
    throw new TypeError(
      `${request.url}: sent with Content-Encoding ${encoding}, which Android's HTTP client does not decode`,
    );
  }
  let body: BodyInit | null = null;
  if (!NO_BODY_STATUSES.includes(status)) {
    const json = (headers.get('Content-Type') ?? '').includes('application/json');
    if (typeof data !== 'string') body = JSON.stringify(data ?? null);
    else if (json || (status >= 400 && android)) body = data;
    else body = fromBase64(data);
  }
  return new Response(body, { status, headers });
}

/** The bytes of base64 text, which may be broken into lines, as Android's encoder breaks it. */
function fromBase64(text: string) {
  const binary = atob(text.replace(/\s/g, ''));
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  return bytes;
}

// The back button presses the first visible control marked data-back. While a dialog is open, it looks only inside the
// one on top: every dialog is GameDialog's modal <dialog>, which keeps the focus inside the top one, so that is the one
// holding the focus. The connection overlay's and the store app's update dialog have no such control, and back does
// nothing in them. Otherwise it looks inside one of the game's overlays marked data-back-scope, which back answers from
// inside: the open game menu. Such an overlay or dialog marks the control that answers it, such as a dialog's Close or
// Cancel or the clear layer under the game menu, and one with no such control, such as a battle's result, must be
// answered on screen. Elsewhere data-back marks a control on the page, such as the menu button in a battle or Back on
// the deck screen. On the home screen itself it does nothing.
// With no dialog open on the startup screen, which shows the loading spinner or what the live update shows in its place,
// back closes the app, as it would without the listener.
function onBack() {
  const dialogs = [...document.querySelectorAll('dialog[open]')];
  const dialog =
    dialogs.find((d) => d.contains(document.activeElement)) ??
    dialogs.at(-1) ??
    document.querySelector('[data-back-scope]');
  if (!dialog && document.querySelector('#app .mp-startup')) {
    plugin('App').exitApp();
    return;
  }
  const target = [...(dialog ?? document).querySelectorAll<HTMLElement>('[data-back]')].find(
    (e) => e.getClientRects().length > 0,
  );
  target?.click();
}

/** Whether the client runs inside the store app. */
export function isNative() {
  return native;
}

/**
 * The live update's module, next to this one. It is imported by a name rather than a literal, which the build would wrap
 * in its preload helper, so the import stays a plain import() and the module stays small.
 */
const LIVE_UPDATE = './live-update.js';
let liveUpdateState: Promise<'on' | 'off'> = Promise.resolve('off');

/**
 * Called by index.html inside the app before Blazor starts, which waits for it: brings the client up to date first
 * (live-update.js).
 */
export function beforeStart() {
  // An error of the check itself, rather than of a download, starts the built-in copy.
  liveUpdateState = (
    import(/* @vite-ignore */ LIVE_UPDATE) as Promise<typeof import('./live-update.js')>
  )
    .then((m) => m.liveUpdate(plugin))
    .catch(async (error: unknown) => {
      console.error('[live-update]', error);
      await leaveBrokenCopy();
      return 'off' as const;
    });
  return liveUpdateState;
}

/**
 * When the check fails in a downloaded copy, as when that copy's own live-update.js cannot run in this web view, the
 * app goes back to its built-in copy, whose check reads every later deploy. The version left is kept in sessionStorage,
 * and the start in the built-in copy starts itself in place of switching to that version again (BROKEN_KEY in
 * live-update.js). The page reloads, and this never resolves. Resolves at once in the built-in copy.
 */
async function leaveBrokenCopy() {
  try {
    const updater = plugin('CapacitorUpdater');
    const { bundle } = await updater.current();
    if (bundle.id === 'builtin') return;
    sessionStorage.setItem(BROKEN_KEY, bundle.version);
    await updater.reset();
    await new Promise(() => {});
  } catch (error) {
    console.error('[live-update] could not go back to the built-in copy:', error);
  }
}

/**
 * How the app updates its client, as the start found it (live-update.js): 'on' when it updates itself, and 'off' when
 * it runs the client it carries. StoreUpdateDialog.razor sends the player to the store for a client the server refuses
 * in the second case, where a reload would start the same client again.
 */
export function liveUpdate() {
  return liveUpdateState;
}

/**
 * Called when the server refuses the client as too old in an app that updates its client, before the connection
 * overlay's reload: the next start waits longer for the CDN's manifest, as the copy the app runs would be refused again
 * (live-update.js).
 */
export function expectUpdate() {
  sessionStorage.setItem(UPDATE_EXPECTED_KEY, '1');
}

/**
 * Open the app's page in the store: the wrapper hands a page outside the app to the system, which opens the store.
 * The App Store id is in app-info.json, which mobile/bundle.py writes into the app only.
 */
export async function openStore() {
  let url: string;
  if (capacitor?.getPlatform() === 'android') {
    const info = await plugin('App').getInfo();
    url = `https://play.google.com/store/apps/details?id=${encodeURIComponent(info.id)}`;
  } else {
    const { appStoreId } = (await (await fetch('app-info.json')).json()) as { appStoreId: string };
    url = `https://apps.apple.com/app/id${encodeURIComponent(appStoreId)}`;
  }
  location.href = url;
}
