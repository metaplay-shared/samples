# Laying out a game screen

A game screen is a frame the size of the window, not a page that grows with its content. `.mp-screen`, the `main` each
page draws in, does not scroll: what does not fit is cut off. How the screens look is in
[`design/ui-style-guide.md`](design/ui-style-guide.md).

## The frame

- The play area takes most of the screen. Lay the screen out as a few regions with grid or flex, and give the play
  area the rest with `minmax(0, 1fr)` or `flex: 1`. Controls the player needs only now and then float over the play
  area instead of taking a row, as the menu button does.
- Help texts and instructions do not go on the screen, where they take space from the play area for the whole game.
  Put them in a dialog the player opens, or in a hint (an element's `title`, which a tap shows on a touch screen).
- A grid or flex item does not shrink below its content, so one full region pushes the others off the screen. Give
  regions `min-width: 0` and `min-height: 0`, or grid tracks `minmax(0, 1fr)`.
- On a small window, hide or tighten the surroundings with `@media (max-height: ...)` and `(max-width: ...)` before
  shrinking the play area.
- Keep text and controls clear of a tablet's status bar and rounded corners by adding the safe-area insets
  (`--safe-top`, `--safe-right`, ... in `app.css`) to a region's padding. Backgrounds and the board's canvas run to the
  edges.

## Nothing moves when something appears

An element that appears, disappears or changes size moves everything after it, and the player taps the wrong thing.

- Anything that comes and goes has a slot that is always rendered at a fixed size, with the `@if` inside it. Or switch
  `visibility` or `opacity` instead of removing the element. A loading placeholder has the size of its content.
- Toasts, prompts, tooltips and dialogs sit over the screen (`position: absolute` or `fixed`, `popover`, and
  `Modal`, a `GameDialog`, for a dialog, see [`web-client.md`](web-client.md#dialogs)), never in the flow.
- Numbers use `font-variant-numeric: tabular-nums`, and names end in `text-overflow: ellipsis`. A control that becomes
  unavailable stays in place, disabled.
- Motion uses `transform`, never `width`, `height`, `margin` or `top`. Move things with a CSS animation or transition,
  and give an element that code moves every frame `will-change: transform`.

## Scrolling and zoom

No screen scrolls as a whole. A screen that has too little height for its content scales it down instead: the home
screen's panel is laid out for a fixed height, and a shorter window, such as a phone held sideways, scales it to fit
(`--home-scale`, set in `index.html`).

An area that must scroll, such as a long list, gets `overflow-y: auto`, and the regions around it stay in place.

The page does not zoom: `index.html`'s viewport tag has `maximum-scale=1.0, user-scalable=no`, and a `gesturestart`
handler stops Safari's pinch, which ignores the tag. On the battle screen a pinch zooms the board
([`design/input.md`](design/input.md)).

## Checking the fit

Call `ExpectScreenFitsAsync` (`WebClient.Tests/GamePageTest.cs`) from each screen's test with the test ids of the
controls the player must reach, as the home, deck and battle screens' tests do. A screen clips its own content, so it
checks that those controls are in view, not cut off by the window or by a box that clips them. It checks that the screen
fits each of `SupportedWindowSizes`: the desktop and tablet windows of the style guide, and a phone held sideways.
