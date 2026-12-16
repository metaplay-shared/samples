# The installed web app

How the web client behaves when a player adds it to a tablet's home screen, and why it is set up that way.

**Status: built, not yet tried on a device.** Everything here is in the client, apart from the guest handover's
codes, which the game server keeps. [What only a device can show](#what-only-a-device-can-show) lists what has not
been checked on a real iPad or Android tablet.

## What installing is for

The game is a full-screen battle board. A browser tab spends part of a tablet's screen on an address bar and tabs,
and its edge gestures compete with the game's. A player who adds the game to the home screen gets it without any
of that, starting from its own icon.

Installing changes how the client is framed, not what it is. Nothing is downloaded from a store, and there is one
web client and one deploy: the installed app is the client the browser runs, served from the same place.

## What the installed app looks like

- **No browser interface.** The manifest asks for `display: standalone`.
- **Landscape.** The battle is laid out for a wide screen. Android honors the manifest's `orientation`. An iPad
  does not: Safari ignores both the manifest field and the script call that locks orientation. So a tablet held
  upright sees a prompt to turn it, drawn in CSS, the only mechanism that works everywhere. The prompt follows how
  the device is held, not the shape of the window: an iPad held sideways that runs the game in a narrow window
  beside another app (Split View, Stage Manager) is not covered.
- **Drawn to the edges.** The page covers the whole screen, under the status bar and around rounded corners, and
  the panels keep clear of those areas by the insets the device reports.
- **The status bar stays.** An installed web app cannot hide the clock and battery, so the game draws under them.
  Hiding them takes the store app ([`store-app.md`](store-app.md)).
- **Sized for a finger.** Where the pointer is a finger, controls are at least 44 pixels, the text of the panels is
  larger, and the cards grow with the screen. A desktop window of any size keeps the desktop sizes.
- **The page does not zoom.** A pinch never zooms the page. On the battle screen it zooms the board's camera, also
  when it starts on a panel.

## Getting installed

The home screen's menu has Install next to History. What it does depends on the browser:

- **Chromium browsers** offer installing through an event the page can hold and replay, so the link opens the
  browser's own prompt.
- **On an iPad,** Safari has no such event, so the link shows where the command is: the browser's Share menu, then
  Add to Home Screen. Without it, an iPad player has no way to learn that installing is possible. Chrome, Edge and
  Firefox on an iPad have the same command in their Share menu from iOS 16.4, so they get the same instructions.
- **Safari on a Mac** gets its own command, File, then Add to Dock, which came with Safari 17 on macOS Sonoma.
  Safari 17 also runs on older macOS without the command, and its user agent does not name the macOS version, so
  the instructions say that it needs Sonoma.

The link is hidden once the client runs installed, and in a browser that cannot install the game, such as the
in-app browsers on an iPad or Safari 16 on a Mac. An iPad reports the same browser name as a Mac, so the two are
told apart by how many touch points the device reports. One function with no browser in it decides which of these
a browser is from what it says about itself (`PwaPlatform`), so the table of real browsers is a unit test.

## Updates

A player gets a new build the next time the app starts, as in a browser tab: the few files that keep their names
are checked with the server on every start, and one of them names all the others
([`publishing.md`](../publishing.md#deploying-to-the-cloud)).

**There is no service worker.** A service worker would add a second cache in front of the browser's, and the
browser's cache already keeps every hashed file. A battle needs a server, so a cached client would have nothing to play
offline, and the game sends no push notifications, which is the other reason to have one. A second cache is also
the usual way a web app ends up running an old client after a deploy. If push notifications are added later, a
worker comes with them, and it must cache only the hashed files and leave the unhashed ones to the network.

## A player's identity

A guest's credentials are kept in the browser's storage. Two things follow on an iPad:

- **Safari gives an installed app its own storage**, apart from the browser's, so the app would start as a new
  guest. The handover below carries the guest over. Chromium's installed app shares the browser's storage and needs
  nothing.
- **A tab can forget a guest.** Safari may clear the storage of a site that has not been visited for a week. An
  installed app is not subject to that.

The lasting answer to both is a real login, which is outside this design. Once one exists, the handover can go.

## Carrying a guest into the installed app

When Safari creates a web app, from Add to Home Screen on an iPad or iPhone (iOS and iPadOS 17.2 and later) or Add to
Dock on a Mac, it copies the site's cookies into it and no other data. WebKit documents this so that a login survives
installing. A cookie is therefore the one channel from the tab to the app, and the handover is built on it.

- **Arming, in the tab.** Once a session runs, the client sends the guest credential it keeps to the server over the
  session. The server checks that the credential authenticates as the player the session runs as, parks it in the
  database under a single-use code of 128 random bits, and answers with the code and its lifetime. The page writes the
  code into a cookie. Only a tab whose browser installs through Safari's own commands arms (the HomeScreen and Dock
  install routes), on a page that can keep a `Secure` cookie: HTTPS, or a loopback address for development and tests.
- **Exchange, in the installed app.** Before the client starts its first session, an app running installed with no
  stored credential reads the cookie and sends the code to the game server's public web API. The server deletes the
  code and answers with the credential, which the app stores in the SDK's own credentials store, where the session
  then reads it. The app then deletes the cookie, and does so too for an unknown, spent or expired code. With no
  cookie, such a code, or no answer within a few seconds, the app starts as a new guest, as it would without the
  handover. After no answer the cookie stays: the code may still be live, and the app stores a new guest only once
  the server answers, so an app opened offline can try again on its next launch. An app that already has a guest never
  exchanges, so the tab that armed the code never spends it, and a reinstall over an app that has run keeps that app's
  guest.

**Why the page writes the cookie.** The page is served from the environment's CDN and the public web API answers on a
host of its own, so a cookie the API set would belong to the API's host, never reach the page's, and never be copied
into the app. The page writes the cookie on its own origin instead. It is named with the `__Host-` prefix, which makes
the browser refuse it unless it is `Secure`, has no `Domain` and has the path `/`, so no other host can set or read
it. Its lifetime is the code's, so it is gone when the code is, and it is a persistent cookie, which an installed app
keeps more reliably than a session cookie. Its attributes and why are in `GuestHandoverRules.CookieFor`.

**What that costs.** The cookie is readable by the page's scripts. That adds little: the page's storage already holds
the credential itself, which is the more valuable of the two. The cookie also rides on every request the page makes
to the CDN while it lives. So the code is short lived (the runtime option `GuestHandover:CodeLifetime`), single use,
and worth nothing once the app has spent it.

**The code's rules.**

- Single use: the exchange deletes the code, and only the request whose delete removed it gets the credential.
- A tab replaces its code only when it is running out, with less than half its lifetime left, so a tab that stays
  open keeps a live code without minting one on every trigger. A session start and the page coming back into view
  arm on those terms. Opening the install instructions always mints, because an install from this tab may already
  have spent the code it held, which the tab cannot see. A new code deletes the one it replaces, which the tab names
  from its cookie, and every other code of its player, so a player holds one live code at most.
- A mint whose credential does not authenticate as the session's player is refused, and the code the tab held is
  deleted too. With no account switching in the game this does not happen; it is there for when a login can move a
  device to another account, so a handover never carries the account the tab left.
- Nothing is minted while the public web API is off, since no code could then be exchanged.
- An expired code is refused. A sweeper deletes expired codes from the database, since each holds a plaintext
  credential and most are never exchanged.

**Where each half runs.** Arming goes over the Metaplay session, which already authenticates the tab and names its
player, so it needs no web endpoint, no cross-origin rules and no second check of who is asking. The exchange cannot:
the app has no session yet, and having one would create the new guest the exchange exists to avoid. It is the only
web endpoint. The code is its request's plain-text body, which keeps the request one the browser sends without a
preflight, so the boot waits for one round trip, not two. Whoever holds a code can spend it, so the endpoint takes
callers from anywhere. What the cross-origin rules decide is which pages may read its answer: the CDN host beside the
API's host (`<environment>-assets.<domain>` beside `<environment>-public.<domain>`, where `metaplay deploy webclient`
puts the client), origins an environment lists in its options, and loopback pages in local development. The answer
names no wildcard origin and allows no credentials, and is marked `no-store`.

**What is not covered.**

- iOS and iPadOS before 17.2 do not copy cookies into a home-screen app. There the app starts as a new guest, and so
  does an app opened after the code expired. The install instructions say how long the player has.
- Chrome, Edge and Firefox on an iPad also arm, since they install through the Share menu. Whether their home-screen
  apps get Safari's cookies is not known, so the instructions promise the guest only for an app added from Safari.
- The installed app reports what the handover did only to the console and the browser tests, not on screen.

## What only a device can show

No test browser can pretend to be an installed app. The tests cover what a page can decide for itself: which platform
it is on, what the layout does at a tablet's size and with a touch pointer, and the prompt to turn the device. That
the icon, the status bar, the safe areas and the install command come out right is checked by hand on an iPad and on
an Android tablet.

The checks still to be made on an iPad with Safari and an Android tablet with Chrome, served over HTTPS:

- The home-screen icon is the game's, with no black corners, and the app opens with no address bar.
- No panel sits under the status bar or a rounded corner, in landscape.
- Held upright, the prompt to turn shows; turned back, the game is where it was.
- Held sideways with the game in Split View or Stage Manager, in a window narrower than it is tall, the prompt does
  not show.
- A pinch does not zoom the page, on any screen. Safari's handling of this is the least certain part.
- A tap on a disabled button shows its reason, and every button can be hit without zooming.
- Closed and reopened, the app is the same guest, and a new deploy reaches it without clearing anything.
- Install in the menu shows the instructions in a Safari tab and in Chrome on an iPad, and is hidden in the installed
  app.
- The guest handover, on iPadOS 17.2 or later, from a cloud environment over HTTPS. Remove any earlier home-screen copy
  of the game first, since an app that already has a guest never exchanges. Play a battle in Safari, note the player's
  name, add the game to the home screen, and open it within the time the install instructions state: it shows the
  same name and heroes. With Safari's Web Inspector from a Mac, the tab's console shows no arming failure, and the
  app's console shows
  `[GuestHandover] Exchange: Adopted`.

## Where it lives

The page shell, the manifest and the prompt to turn the device are in `WebClient/wwwroot/`. The prompt sits outside
the Blazor app, so it shows while the client loads. The install and the handover's client side are in
`WebClient/scripts/pwa-install.ts` and `WebClient/Services/`, and the codes and their endpoint in
`Backend/Server/GuestHandover/`. `TouchTests` covers the layout and the install link in a touch browser at a tablet's
size, and carries a guest from an iPad tab into two installed apps holding the same cookie: one continues as the
guest, the other starts as a new one.
