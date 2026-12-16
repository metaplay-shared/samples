# UI Style Guide

How to build interface and art that fits Lesser Legends. [`visual-identity.md`](visual-identity.md) says what the game
looks like and why. This guide says how the parts built so far achieve it, so that new screens can copy them instead of
inventing again. Each rule names the code or art that shows it.

The references are the ability cards, the loading screen and icon, the battle's hero plaques and the Sea Chart's
island window. Where this guide and those files disagree, the files are right and this guide needs a fix.

## The comic print

Every new surface is printed in the same five moves. The ability card applies all five, and is the first file to read:
`WebClient/Components/CardView.razor` and the "Ability card" section of `WebClient/wwwroot/app.css`.

1. **An ink outline on everything that stands on its own.** Boxes, stickers, chips and lettering carry an outline in
   `--ink` (midnight navy). Never use black or gray for an outline. Inside the card the outline is sized from the
   card's width, and on screen-sized elements, such as the loading screen's caption box, in pixels.
2. **A hard offset shadow, not a soft one.** A printed element casts a solid shadow with no blur, down and to the
   right. It is solid ink where it falls on the element's own surface, such as the card's caption, and see-through
   where it falls on the scene behind, such as under the card and the loading caption. SVG stickers and transparent
   pictures use `filter: drop-shadow(...)` the same way. A blurred shadow is only for a glow, such as the gold around a
   playable card.
3. **Flat, saturated fills.** Each color comes from the palette and fills its shape flat. Gradients are kept for
   material: the silver and gold bands of upgraded cards, and the shade that keeps a title readable over art.
4. **Marble caption boxes for words.** Text that explains something sits in a `--marble` box with an ink outline and ink
   text: the card's caption and the loading screen's message. Popups are caption boxes too: the Sea Chart's flare, the
   game menu's panel, the hint a tap shows, the error bar (in the attack's red, with marble text), and every dialog. A
   dialog is the loudest of them: halftone dots fill its lower corner, a gold slab stands behind it, and its heading is
   a tilted sticker in the display lettering that stands half out of the top-left corner, landing after the panel. Its
   buttons are inked and of one size. The one action a dialog asks for is gold, and one that cannot be undone is red. A
   new dialog is a `Modal` (`WebClient/Components/Modal.razor`, [`web-client.md`](../web-client.md#dialogs)), with an
   `h2` as its first child and `.ll-btn` inside it, and gets the look from `.ll-modal`. A dialog the player may dismiss
   marks its Close or Cancel with `data-back`, which Android's back button presses.
5. **A slight tilt on display elements.** Mastheads, captions, tags and stickers lean a few degrees, as if pasted on,
   and stickers set side by side lean in turn. Body text, buttons and anything the player scans in a list stay
   straight.

## Tokens

The tokens are in the `:root` block at the top of `app.css`. Use them by name. A raw color in a new rule needs a
reason, and a new color needs a token.

Rules of use that the values do not show:

- `--ink-rgb` and `--gold-rgb` are for see-through ink and gold, as in `rgba(var(--ink-rgb), …)`.
- Each hero has one color token (`--hero-*`) for its band, corner box and plaque. A new hero gets one token.
- An enemy's plaque band is `--foe`, the board's bandit orange a shade deeper so the marble lettering reads. An
  elite's or a boss's takes the rim color the board draws it with.
- `--drained` is a `filter`, not a color: a card the player cannot play, a hero that is down.
- The step colors (`--step-*`) say what a step does. Move and attack match the board's highlights, so the card and the
  board say the same thing.
- The three card fonts have one role each: `--font-card-display` for logos and mastheads in uppercase,
  `--font-card-num` for numbers and short labels, and `--font-card-body` for sentences in caption boxes.

All the fonts are served with the client, so a screen never loads a font from another origin. A new weight is a new
subset file and a new `@font-face`, and adds to the download.

## Techniques to reuse

- **Size a component from its own width.** The card is a size container (`container-type: inline-size`), and every
  length inside it is in `cqw`, hundredths of its width. A screen sets only `--card-w`, and the card draws the same at
  every width the screens give it. Use this for any component shown at more than one size.
- **Outlined lettering.** `-webkit-text-stroke` with `paint-order: stroke fill` puts the outline behind the fill, so
  thick outlines do not eat the letters. Add an offset `text-shadow` in ink for the block shadow. See
  `.ll-card__title` and `.ll-card__sticker b`.
- **Fit text in C#, not in a script.** `WebClient/Components/CardTitleFit.cs` picks the name's font size from measured
  letter widths, so no word overflows and the name takes at most two lines. It runs during render, with no layout
  pass. `CardTitleFitTests` covers it. Use the same approach for any other display text with a fixed box.
- **Keep phrases together.** The caption joins a number to its word with non-breaking spaces, so a line breaks only
  at the " · " separators. "Range 4 · 3" on one line and "targets" on the next reads as a different rule.
- **Symbols are inline SVG in C#.** `WebClient/Components/CardSymbols.cs` draws the stickers on a 100-unit box and the
  icons on a 24-unit box. A sticker's shape carries the class `ll-shape`, and CSS fills it with the step's color. A new
  symbol goes there, not into an image file. The Sea Chart's battle badges are the one exception: its labels are drawn
  by `chart-bridge.js` outside Blazor, so their four symbols are SVG strings there (`SYMBOLS`).
- **Animate only opacity and transform.** The playable card's breathing rim is a separate layer whose opacity fades,
  so the browser does not repaint the card (`.ll-card--playable .ll-card__frame::before`). The Play button's glow uses
  the same trick. Every looping animation has a `prefers-reduced-motion` rule that stops it.
- **States are printed, not tinted.** A card the player can play has a breathing gold rim. A picked card has a still
  gold rim and is raised. A card the player cannot play is drained of color with `--drained`, as
  [`visual-identity.md`](visual-identity.md#interface-language) describes for used actions. The rim stands off the
  card's edge by a thin ring of ink, so it does not merge with a gold or silver band beside it.
- **Leave room for what breaks the frame.** Stickers hang past the card's left edge, and badges sit above its top
  edge. The containers that hold cards (`.ll-card-row`, the deck screen's `.ll-deck__row` and `.ll-stock__items`) pad
  for them. A scrolling
  container clips in both directions, so the battle's left panel (`.ll-side--left`) pads its plaques for the controlled
  plaque's rim and for the status sticker that hangs past a plaque's right edge.
- **Let a portrait's head rise over its box.** The plaque's portrait is the hero's standee picture, placed per hero with
  CSS variables and clipped by a `clip-path` polygon to the inside of the box, except for a window above it where the
  head rises past the top edge (`.ll-plaque__portrait`). The window is narrow where the picture has other tall parts,
  such as Thessa's door.
- **Show a changing state as a sticker, not a line of text.** What a hero is doing is a sticker positioned over its
  plaque's edge (`.ll-plaque__status`), so the plaque keeps its size and the panels under it do not move when the state
  changes. Each state has its own print: a red stamp, a green stamp with a check for a partner who is ready, a marble
  caption, a gold tag. A long text is capped in width and clamped to two lines, with the whole text in its `title`.
- **Hang a panel's companion beside it with an anchor, not inside it.** A scrolling panel clips what reaches past its
  edge, so the partner's raised card (`.ll-raised`) is rendered outside the left panel and placed beside the plaque
  with CSS anchor positioning (`anchor-name` on the plaque, `position-anchor` on the card). The panel's layout never
  changes, and a fallback position covers a browser without anchors.
- **Label a figure on the board in DOM, not in WebGL.** A name over a figure is an HTML element over the canvas, as the
  Sea Chart's names are. The board reports where it drew the figure's head after each frame (`figureTop`, `onDrawn`)
  and `board-bridge.js` moves the label there (`.ll-board-tag`). It takes no pointer, so the hexes under it still take
  clicks, and it stays hidden until the board has placed it. A ping's speech balloon (`.ll-speech`, `speech.js`) is
  placed the same way. Its tail is an ink wedge with a marble one inside it, both skewed together to lean toward the
  hero when the balloon is pushed aside.
- **A hovered control never changes its size.** Hover paints a control and lifts it, and a press pushes it down. Set
  a control's padding, font and size in its own rule, never in one that names `:hover` or `:active`: the pseudo-class
  raises the rule's specificity, so its size wins over a more specific size rule for one button and the button
  shrinks or jumps when the pointer enters. A hover may scale a control up, never down. `stylesheet.test.ts` checks
  both in `app.css`.
- **Scale small text for a finger, and keep clear of the screen's edges.** Small text multiplies its size by
  `--text-scale`, which is larger under touch. Anything at a screen edge adds `--safe-top`, `--safe-right`,
  `--safe-bottom` or `--safe-left`, which an installed app sets for the status bar and rounded corners.
  [`installed-web-app.md`](installed-web-app.md#what-the-installed-app-looks-like) describes both.
- **A panel instead of a dialog when the scene behind it matters.** The co-op search is a caption box at the foot of
  the home screen's side panel (`.ll-search`), not a dialog, so the Sea Chart stays in view while the ships move. It has
  the dialog's print: a marble box with an ink outline and a hard shadow, the heading as a tilted gold sticker, and
  inked buttons. Its status line is a box of two lines, so a longer text never changes the panel's size.
- **Mark where a drag may land from CSS alone.** While a card or a Deed is lifted on the deck screen, the root
  carries `data-dragging` with its kind and side, and the place under the pointer carries `data-over`, so the
  stylesheet draws every outline ([`screens.md`](screens.md#deck)). The script decides nothing the stylesheet can
  show (`deck-drag.ts`, `.ll-slot::after`).
- **Change screens with an iris.** The way into a battle ([`screens.md`](screens.md#into-the-battle)) is an animated
  `radial-gradient` (`.ll-cover`), sized through a registered custom property (`@property --iris`) so the browser
  can animate it. Reduced motion gets a fade.
- **Wait for the picture before its entrance.** `index.html` keeps the loading screen's wordmark hidden until the image
  has loaded, then plays the slam once (`.ll-startup-first`). An entrance that plays over an empty box is lost.

## Generated art

Every generated picture in the game is made with Nano Banana 2.1, in the **Mythic Comic** style of
[`visual-identity.md`](visual-identity.md#visual-thesis-mythic-comic). Use the same model and the same style for new
art, so it sits beside the old. [The recipe](#the-recipe) below has the exact prompt wording and the reference
images.

### What is generated and what is drawn in code

Generated illustration is kept for pictures with a character or a scene in them: card art, cover art, standees, the
wordmark's lettering and the game's icon. Everything the player reads as interface stays code-native SVG and CSS:
frames, stickers, icons, highlights, chips, badges and caption boxes. That keeps the interface sharp at every size,
cheap to change, and consistent with the token colors.

The art is under `WebClient/wwwroot/art/`, with the icons beside it
([`publishing.md`](../publishing.md#installing-as-an-app)). Card art is one picture per base card, which its upgrades
share, generated at 3:4 and cropped by CSS from the top, so the subject sits in the upper two thirds. The cover leaves
its middle open for the wordmark. The wordmark and the emblem are generated on green and keyed. The key art and the
standee sources in `tools/standee-art/` are the style reference for every generated picture.

### The recipe

- **Model.** The Gemini API model `gemini-nano-banana-2.1`, with `responseModalities: ["IMAGE"]` and
  `imageConfig.aspectRatio`. It returns JPEG data even when asked for PNG.
- **Always send a style reference.** Every picture so far was generated with the key art attached
  (`tools/standee-art/key-art.png`). The card art used the key art alone. The wordmark, the cover and the icon
  also had a finished card attached, so they matched the cards.
- **Name the hero by what the reference shows.** "Thessa, the muscular woman in the cobalt blue dress with bronze armor
  and the huge bronze temple door from the reference image" keeps her the same person across all her cards.
- **One style block, word for word, in every prompt of a set.** The card art used this one:

  > Style: match the reference key art exactly: classic superhero comic book illustration modernized, thick expressive
  > black ink outlines, flat saturated colors, ultramarine and violet shadows, subtle halftone dots, dramatic
  > foreshortening, dynamic action pose, speed lines. Sunlit Greek island setting. Vertical trading-card illustration,
  > the character large and centered in the upper two thirds, simple bold background with a radial burst of speed
  > lines in one or two flat colors. No text, no letters, no logos, no borders, no frame, no speech bubbles.

- **One action and one flat background per picture.** A card's prompt is the hero, one verb that shows what the card
  does ("swinging the bronze door sideways like a giant bell clapper and striking a bronze-masked bandit"), and a
  background of one or two flat colors ("flat terracotta orange with cream shockwave rings"). Vary the background color
  across a hero's set, so the hand does not read as one color.
- **No text in the picture.** Names, numbers and labels are set in the interface's own fonts. Lettering is generated
  only for the wordmark, and that was generated alone.
- **Transparency is keyed from green.** The model cannot make a transparent picture. Ask for a flat pure green
  (`#00FF00`) background, then key it: alpha from how much greener a pixel is than its red and blue
  (`g - max(r, b)`, fully opaque at 25 or less and fully clear at 85 or more), and pull green spill down to
  `max(r, b)`. Crop to the opaque area afterward.
- **Make variants and choose at the size they are seen.** The emblem was picked from several variants by how each read
  at tab-icon sizes on cobalt, on a dark tab and on white. A navy plume vanished on the dark tab, so it became red. The
  card layout was picked from three layouts, then from three variants of the merged one, compared side by side in the
  real client. Expect to make several rounds.
- **Encode for size.** Pictures with full color are WebP. Opaque icons are reduced to 256 colors. Never reduce a
  picture with soft transparent edges to 256 colors: ImageMagick's palette PNG keeps only fully clear and fully solid
  pixels, so the edge comes out stair-stepped. The commands are in
  [`publishing.md`](../publishing.md#the-icons-and-splash-screens).
- **Keep a screen's first download small.** Art loads where it is first needed. The card art and the Barlow fonts load
  with the first deck or battle screen, not the home screen. The cover and wordmark load during the loading screen,
  while .NET downloads.

## How a visual change is made

The changes above followed the same process, and new ones should too.

1. **Offer two to four directions side by side** before building one in full, and say what each gives up. Merging the
   best parts of two is a normal result.
2. **Check in the real client, at named sizes**: the window sizes in `SupportedWindowSizes`
   (`WebClient.Tests/GamePageTest.cs`), desktop and touch, and a phone held sideways. Text that must fit, such as card
   names, is checked for every value in the config, not for a sample.
3. **Put before and after screenshots in the pull request**, as [`AGENTS.md`](../../AGENTS.md#workflows) describes.
4. **Measure what the change adds** to the download and, for a first screen, to the load time.
5. **Update [`visual-identity.md`](visual-identity.md)** with what the player now sees, and this guide with any new
   technique or token.

## Where the interface does not follow this yet

The cards, the wordmark, the loading screen, the battle's hero plaques and phase banners, the Sea Chart's island window
and the deck screen are in the comic print. Most other screens still use the style from before it, and are the places to
bring in line:

- **Serif type.** Headings, hero names, the hero panel's stats, the muster's seats and the Play button use `--serif`.
  The comic print's display type is Barlow Condensed and Lilita One.
- **Soft panels.** `.ll-panel`, `.ll-btn` and the home screen's side panel are see-through navy with a thin
  `--panel-edge` border, rounded corners and soft shadows, not ink outlines and hard shadows.
- **Parchment.** `--paper`, `--paper-deep`, `--paper-edge` and `--paper-ink` are the parchment look from before the
  comic print. The draw and discard piles (`.ll-pile`) still use them. In the comic print they would be marble boxes
  with ink outlines.
- **Two colors per hero.** The line naming who plays the card in play (`.ll-inplay__who`) and the matchmaking seats
  use `--seat0` and `--seat1`, lighter than the heroes' own cobalt and magenta that the cards, the plaques and the
  board's pieces use.
- **Raw ink colors.** A rule writes `rgba(23, 22, 47, …)` where `rgba(var(--ink-rgb), …)` would serve.
- **The ships' names on the Sea Chart** (`.ll-chart-label`) outline in `--bg-secondary` and `--cream` instead of
  `--ink` and `--marble`, and are set in the system font. The islands' name plates are in the comic print.

Two gaps in the art pipeline are known:

- **The generation sources are not committed.** The 4K wordmark, the square splash without its title and the emblem
  alone exist only in old scratch folders. Regenerating or re-cropping them would need a home such as
  `tools/brand-art/`, as `tools/standee-art/` is for the standees.
- **The icons are exported by hand.** One committed master emblem and a script that writes every icon size would keep
  the maskable safe zone and the opaque-icon rule from drifting.
