# Presentation: the Globe and the Screens

How Megaton looks and is played, on every client.

## Portrait first

The game targets **phones and tablets held upright**. Every screen is a single portrait column, centered
rather than stretched on wider screens. The web client can be installed to a phone's home screen.

## The globe

The battle is read off a **stylized 3D globe**. Each nation is shown as a colored region with its cities
on it, labelled with their remaining population so the table can read who is winning. Missiles arc
between cities for their whole flight and detonate on impact.

- **Territory is presentation only.** Where a nation is placed does not affect play. Placement is
  shuffled per match and computed the same way on every client.
- **Motion is smooth between updates.** The renderer is told what is in flight and when it lands, and
  animates the flight itself, by the match's clock. A missile detonates when it reaches its target, and one the
  match takes away before it lands fades out without a blast. Every client decides this the same way.
- **The world geometry is baked offline** and shipped as a static file, so the client does no map
  processing at run time.
- **The web client honours reduced motion**, following the browser's `prefers-reduced-motion` setting.

## Screens

- **Main menu** — the logo and Play over a slowly rotating globe with ambient missile traffic.
- **Finding a match** — a radar animation, the countdown, "Start now" and "Leave queue".
- **Briefing** — the nations in the match, their colors, and which one is the player's.
- **In match** — the globe with the round clock over it, and the player's arsenal below it showing each
  warhead's charge.
- **Targeting** — arm a ready warhead, then tap an enemy city. The launch shows immediately, before the
  server confirms it.
- **Eliminated** — keep watching, or leave.
- **Round over** — the result over the globe, and a way back to the menu.

Every client shows the same screen for the same state. Which screen shows, when Play can be pressed and what the
screens say are decided once, in the code every client shares. So are the globe's scenes and the moments it starts
over, between the menu and a match and from one match to the next. Each client draws them its own way.

When the connection is lost, every client reconnects on its own a few times in a row when the SDK recommends it, and
otherwise tells the player why and offers to reconnect, with the same texts. The web client also reconnects without
the player when the page shows again.

## Code

The code maps are in [`WebClient/README.md`](../../WebClient/README.md) and
[`UnityClient/README.md`](../../UnityClient/README.md). What the screens decide is in `ClientCore/`. The
files every client draws with (the baked globe, the logo and the display font) are in `ClientAssets/`. The globe bake
is in `tools/GlobeBake/`.
