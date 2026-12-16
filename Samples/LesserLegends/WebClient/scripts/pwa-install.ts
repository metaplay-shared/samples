// What Install in the home screen's menu needs from the browser (docs/design/installed-web-app.md). It gathers what the browser says
// about itself, and keeps Chromium's install prompt to replay. Which route that makes is decided in C#
// (Services/PwaPlatform.cs), so the table of browsers is a unit test.
//
// index.html loads this module before Blazor starts, because Chromium fires beforeinstallprompt once, possibly before
// .NET runs. The install service (Services/InstallService.cs) imports the same URL, which gives it the same module and
// the prompt it kept.

import type { DotNetRef } from './dotnet.d.ts';
import { isNative } from './native-shell.js';

/** Chromium's install prompt, which no DOM type describes. */
interface InstallPromptEvent extends Event {
  prompt(): Promise<unknown>;
}

declare global {
  interface Navigator {
    /** Safari's: whether the page runs as a web app added to the home screen. */
    standalone?: boolean;
  }
}

let deferred: InstallPromptEvent | null = null;
let listener: DotNetRef | null = null;

function notify() {
  listener?.invokeMethodAsync('OnInstallChanged').catch(() => {});
}

window.addEventListener('beforeinstallprompt', (ev) => {
  // Keep the prompt for the menu's Install, in place of the browser's own banner.
  ev.preventDefault();
  deferred = ev as InstallPromptEvent;
  notify();
});

window.addEventListener('appinstalled', () => {
  deferred = null;
  notify();
});

// Installed, or the store app, which needs no installing.
function isStandalone() {
  return (
    isNative() ||
    matchMedia('(display-mode: standalone)').matches ||
    matchMedia('(display-mode: minimal-ui)').matches ||
    navigator.standalone === true
  );
}

/** What the browser says about itself: PwaProbe in Services/PwaPlatform.cs. */
export function readPlatform() {
  return {
    userAgent: navigator.userAgent || '',
    maxTouchPoints: navigator.maxTouchPoints || 0,
    standalone: isStandalone(),
    canPrompt: deferred !== null,
  };
}

/** Call the install service's OnInstallChanged when a prompt arrives, is spent or the game is installed. */
export function watch(dotnetRef: DotNetRef) {
  listener = dotnetRef;
}

// The guest handover's cookie (Services/GuestHandover.cs, docs/design/installed-web-app.md). Safari copies a site's cookies into a web
// app when it is added to the home screen or the Dock, and nothing else, so a code in a cookie is what reaches the
// installed app. The attributes are decided in C# (GuestHandoverRules.CookieFor).

/** The handover cookie's value, or null. */
export function readCookie(name: string) {
  const prefix = name + '=';
  const found = document.cookie.split('; ').find((c) => c.startsWith(prefix));
  return found ? decodeURIComponent(found.substring(prefix.length)) : null;
}

/** Set a cookie from its whole Set-Cookie-style string. */
export function writeCookie(cookie: string) {
  document.cookie = cookie;
}

/** Show the browser's install prompt kept from beforeinstallprompt. It can be shown once. */
export async function promptInstall() {
  const prompt = deferred;
  if (!prompt) return;
  deferred = null;
  notify();
  try {
    await prompt.prompt();
  } catch {
    // The browser declined to show it. The link is gone either way, since the prompt was spent.
  }
}
