// The bridge between the battle screen and the 3D board (board/board.js). The screen mounts the board in an element with
// the island's terrain, then sends the presenter's state as JSON when it changes; the board reads the latest state on
// every frame.
// Hex clicks go back to .NET, and so does the figure the player inspects: the one a mouse hovers, which the battle screen
// shows on its plaque. A touch, or a pen, has no hover: holding a finger on a figure inspects it, and so does tapping a
// figure when the tap did nothing else (the screen answers what each click did), and it stays inspected until the next
// press. When the player plays both heroes, Tab goes back to .NET too, to switch between them. The battle screen's name
// tags over the partner's hero and the speech balloons of pings (speech.js) are plain DOM over the board, and each frame
// the board draws moves them over their figures.
import {
  type Board,
  type BoardState,
  type Figure,
  type Hex,
  type TerrainCell,
  createBoard,
  pageRenderConfig,
} from './board/board.js';
import type { DotNetRef } from './dotnet.d.ts';
import { insetFrom } from './inset.js';
import { hearPings, placeSpeech, silenceAll, speaks } from './speech.js';
import { hideTip } from './tip.js';

// The battle screen's hand motion (hand-motion.js), which lives as long as the screen, across the boards it mounts.
export { attach as attachHand, detach as detachHand } from './hand-motion.js';

// A pinch on the battle screen belongs to the board, which zooms its camera with it. Safari on iOS zooms the page
// through touch-action: none unless the pinch's touch moves are cancelled, besides its gesture events (index.html). The
// pointer events the board reads still arrive. Only the battle screen cancels them, so a touch scroll elsewhere never
// waits for the page's script.
// The element whose pinch is held, and the controller that removes its listener.
let pinchHeld: { root: HTMLElement; listening: AbortController } | null = null;
const keepTwoFingers = (ev: TouchEvent) => {
  if (ev.touches.length > 1) ev.preventDefault();
};

/** Keep a pinch on the battle screen's element from zooming the page. */
export function holdPinch(root: HTMLElement) {
  pinchHeld?.listening.abort();
  pinchHeld = { root, listening: new AbortController() };
  root.addEventListener('touchmove', keepTwoFingers, {
    signal: pinchHeld.listening.signal,
    passive: false,
  });
}

/** Stop holding the element's pinch. A screen disposed after the next one has held its own leaves that one alone. */
export function releasePinch(root: HTMLElement) {
  if (!pinchHeld || pinchHeld.root !== root) return;
  pinchHeld.listening.abort();
  pinchHeld = null;
}

let board: Board | null = null;
// The state the board draws, and whether the battle mounted now has sent one. A dispose, and so each mount, clears both.
let state: BoardState = {};
let received = false;
let dotnet: DotNetRef | null = null;
// Follows the sizes of the panels around the board while one is mounted, or null.
let panelWatch: (() => void) | null = null;
// Counts mounts, so a board that finishes loading after a newer mount (or a dispose) is thrown away.
let generation = 0;
// The battle screen to tell when Tab is pressed, for a player who plays both heroes, or null. It is set apart from the
// board, so Tab works while the board is still loading.
let seatKeys: DotNetRef | null = null;

// In a dialog or a text field, keys do what they do there: Tab moves the focus, and the board's camera keys type.
const inField = () =>
  !!document.activeElement?.closest(
    'dialog, [role="dialog"], input, textarea, select, [contenteditable]',
  );

window.addEventListener('keydown', (ev) => {
  if (ev.key !== 'Tab' || !seatKeys || inField()) return;
  ev.preventDefault();
  seatKeys.invokeMethodAsync('OnSwitchSeat').catch(() => {});
});

/** Make Tab call the screen's OnSwitchSeat instead of moving the focus, or stop it with null. */
export function watchSeatKeys(dotnetRef: DotNetRef | null) {
  seatKeys = dotnetRef;
}

// The id of the figure inspected, or -1, and whether a touch inspected it, so that it stays until the next press.
let inspected = -1;
let pinned = false;

// The screen pixels from the window's top right corner within which a figure's base puts its standee under an enemy's
// plaque where it usually stands (app.css, .ll-plaque--foe): the plaque's width and its margin, and its bottom, each
// with about a standee's half width or height added.
const UNDER_PLAQUE = { right: 280, bottom: 340 };

/** Whether the figure's standee would stand under an enemy's plaque in its usual corner. */
function underPlaque(fig: Figure) {
  const at = board?.screenOf(fig.q, fig.r);
  return !!at && at.x > innerWidth - UNDER_PLAQUE.right && at.y < UNDER_PLAQUE.bottom;
}

/**
 * Inspect a figure, or none with null, and tell the battle screen if that changed, with whether the figure stands
 * where the plaque usually goes, so the screen puts it aside.
 */
function inspect(fig: Figure | null, pin = false) {
  const id = fig ? fig.id : -1;
  pinned = fig !== null && pin;
  if (id === inspected) return;
  inspected = id;
  dotnet
    ?.invokeMethodAsync('OnFigureInspected', id, fig !== null && underPlaque(fig))
    .catch(() => {});
}

// The next press ends a touch's inspection. A press that taps or holds a figure inspects it again once it is a tap or
// a hold.
window.addEventListener('pointerdown', () => pinned && inspect(null), true);

function figureAt(q: number, r: number) {
  for (const fig of state.figs ?? []) if (fig.alive && fig.q === q && fig.r === r) return fig;
  return null;
}

// The panels around the board, each a child of the battle screen next to the board's element: the left panel, and the
// tray, the band along the bottom that the hand and the turn controls reach into (app.css,
// --hud-bottom). The retreat above End turn is not counted: the board may run under it, as under the step banner over
// the hand.
const PANEL_SELECTOR = ['.ll-side--left', '.ll-tray'].join(', ');

/** The panels the battle screen shows. */
function panelsOf(host: HTMLElement) {
  return host.parentElement
    ? [...host.parentElement.querySelectorAll(`:scope > :is(${PANEL_SELECTOR})`)]
    : [];
}

/**
 * The screen pixels the battle's panels cover on each side of the board's element, { left, right, top, bottom }, read
 * from where they are laid out. Their sizes change with the screen and the pointer (app.css), so they are measured, not
 * assumed. A panel the screen does not show covers nothing.
 */
function measureInset(host: HTMLElement) {
  return insetFrom(
    host.getBoundingClientRect(),
    panelsOf(host).map((panel) => panel.getBoundingClientRect()),
  );
}

/**
 * Tell the board the panels' measured inset whenever a panel appears, goes, changes size or moves. Layout callbacks
 * drive it, not the board's frames, which a test's lite board draws once a second.
 *
 * A panel's size changes with the element's along the edge it spans: the tray spans its width, and the left panel its
 * height. A panel can also move without changing size, because its distance from the screen's edge
 * includes the device's safe area (app.css, --safe-*): turning a tablet over swaps the left and right safe areas, and
 * leaves the window's size as it was. So a resize of the window, or a turn of the screen, measures again too, a frame
 * later, once the page is laid out for the new safe areas.
 */
function watchPanels(host: HTMLElement, created: Board) {
  let last = JSON.stringify(created.inset());
  const update = () => {
    const inset = measureInset(host);
    const json = JSON.stringify(inset);
    if (json === last) return;
    last = json;
    created.setInset(inset);
  };
  // Observing an element reports its size once, so a panel that appears is measured without a call here.
  const sizes = new ResizeObserver(update);
  const observePanels = () => {
    sizes.disconnect();
    for (const panel of panelsOf(host)) sizes.observe(panel);
  };
  const isPanel = (node: Node) => node instanceof Element && node.matches(PANEL_SELECTOR);
  const children = new MutationObserver((records) => {
    if (records.some((r) => [...r.addedNodes, ...r.removedNodes].some(isPanel))) observePanels();
  });
  if (host.parentElement) children.observe(host.parentElement, { childList: true });
  observePanels();
  let pending = 0;
  const later = () => {
    cancelAnimationFrame(pending);
    pending = requestAnimationFrame(update);
  };
  addEventListener('resize', later);
  addEventListener('orientationchange', later);
  screen.orientation?.addEventListener('change', later);
  return () => {
    sizes.disconnect();
    children.disconnect();
    cancelAnimationFrame(pending);
    removeEventListener('resize', later);
    removeEventListener('orientationchange', later);
    screen.orientation?.removeEventListener('change', later);
  };
}

/**
 * Build the board in an element. A board already mounted is disposed first. `terrain` is the map, a list of
 * { q, r, type, spawn }. The board is framed inside what the panels around it leave free, and follows their sizes.
 */
export async function mount(host: HTMLElement, terrain: TerrainCell[], dotnetRef: DotNetRef) {
  dispose();
  const mine = ++generation;
  dotnet = dotnetRef;
  const created = await createBoard(host, {
    ...pageRenderConfig().board,
    terrain,
    inset: measureInset(host),
    getState: () => state,
    takesKey: () => !inField(),
    onDrawn: placeTags,
    onClick: (hex, ev, figure) => {
      // A click with a modifier key pings the hex for the partner (docs/design/pings-and-signals.md). Cmd for a Mac, where
      // Ctrl-click is also the context menu's click. A ping goes to the figure whose standee was clicked, which stands
      // over the hexes behind it, and a step to the hex under the pointer.
      const signal = ev.altKey || ev.ctrlKey || ev.metaKey;
      const at = figure ?? hex;
      dotnet
        ?.invokeMethodAsync<boolean>('OnHexClicked', hex.q, hex.r, signal, at.q, at.r)
        .then((handled) => {
          const fig = ev.pointerType !== 'mouse' && !handled ? figureAt(hex.q, hex.r) : null;
          if (fig) inspect(fig, true);
        })
        .catch(() => {});
    },
    onHold: (hex) => {
      const fig = figureAt(hex.q, hex.r);
      if (fig) inspect(fig, true);
    },
    onHover: (hex, ev) => {
      // A finger or a pen inspects nothing by passing over hexes: its press is a tap, a hold or a drag, not a hover.
      if (ev && ev.pointerType !== 'mouse') return;
      pointAt(hex);
      if (pinned) return;
      inspect(hex && ev ? figureAt(hex.q, hex.r) : null);
    },
  });
  if (mine !== generation) {
    created.dispose();
    return false;
  }
  board = created;
  overlay = host.parentElement;
  panelWatch = watchPanels(host, created);
  return true;
}

/**
 * Put each name tag the battle screen shows next to the board (.ll-board-tag, BattleScreen.razor) over its figure, as
 * the board last drew it, and the speech balloons over their heroes (speech.js). A tag whose figure is not drawn is
 * hidden, and so is one whose hero speaks: the balloon stands in its place while it shows. Blazor renders the tags
 * without a style, so the transform set here stays across its renders.
 */
function placeTags() {
  if (!board || !overlay) return;
  // Live lists, so a frame with no tags, as in every solo battle, costs no query.
  tagList ??= overlay.getElementsByClassName('ll-board-tag');
  speechLayer ??= overlay.getElementsByClassName('ll-speech-layer');
  const speaking = hearPings(speechLayer[0]!, board.pings());
  if (!tagList.length && !speaking) return;
  const box = overlay.getBoundingClientRect();
  // The layer's padding is the screen's safe area (app.css), which the balloons keep out of too. It is read before
  // the tags are written, so the read forces no style recalculation.
  const safe = speaking && getComputedStyle(speechLayer[0]!);
  for (const tag of tagList as HTMLCollectionOf<HTMLElement>) {
    const fig = Number(tag.dataset.figure);
    const at = speaks(fig) ? null : board.figureTop(fig);
    const place = at
      ? `translate(${Math.round(at.x - box.left)}px, ${Math.round(at.y - box.top)}px) translate(-50%, -100%)`
      : '';
    // A figure that stands still costs no style writes.
    if (tag.dataset.placed === place) continue;
    tag.dataset.placed = place;
    tag.style.visibility = at ? 'visible' : 'hidden';
    if (at) tag.style.transform = place;
  }
  if (!speaking) return;
  const inset = board.inset();
  const edge = (side: 'left' | 'right' | 'top' | 'bottom') =>
    Math.max(
      inset[side],
      parseFloat((safe as CSSStyleDeclaration).getPropertyValue(`padding-${side}`)) || 0,
    ) + SPEECH_EDGE;
  placeSpeech(
    (fig) => {
      const at = board!.figureTop(fig);
      return at ? { x: at.x - box.left, y: at.y - box.top } : null;
    },
    {
      left: edge('left'),
      top: edge('top'),
      right: box.width - edge('right'),
      bottom: box.height - edge('bottom'),
    },
  );
}

/** The battle screen's name tags and its speech layer, found once per mount. */
let tagList: HTMLCollectionOf<Element> | null = null;
let speechLayer: HTMLCollectionOf<Element> | null = null;
/** The element the board's host stands in, which holds the tags and the speech layer. */
let overlay: HTMLElement | null = null;
// How far the speech balloons keep from the edges of what the panels and the safe area leave free, in pixels.
const SPEECH_EDGE = 6;

/**
 * Resolves once the board has drawn its first frame, or after `limitMs`, so the wait stops polling. The battle's
 * entrance (Home.razor) opens its cover on the board when it has drawn; BattleEntry opens it after the same limit
 * by itself.
 */
export function firstFrame(limitMs: number) {
  return new Promise<void>((resolve) => {
    const until = performance.now() + limitMs;
    const check = () => {
      if ((board?.stats.frames ?? 0) > 0 || performance.now() >= until) resolve();
      else requestAnimationFrame(check);
    };
    check();
  });
}

/** The hex the mouse rests on as last told to .NET, as "q,r", or '' off the board. */
let pointedAt = '';

/** Tell .NET where the mouse rests when that changes, for the partner's board. .NET paces the sends. */
function pointAt(hex: Hex | null) {
  const at = hex ? `${hex.q},${hex.r}` : '';
  if (at === pointedAt) return;
  pointedAt = at;
  dotnet?.invokeMethodAsync('OnPointerAt', !!hex, hex?.q ?? 0, hex?.r ?? 0).catch(() => {});
}

/** Replace the state the board draws (board/types.ts, BoardState). */
export function setState(json: string) {
  state = JSON.parse(json);
  received = true;
}

export function dispose() {
  generation++;
  state = {};
  received = false;
  inspect(null);
  hideTip();
  pointedAt = '';
  tagList = null;
  speechLayer = null;
  overlay = null;
  silenceAll();
  panelWatch?.();
  panelWatch = null;
  if (board) {
    board.dispose();
    board = null;
  }
  dotnet = null;
}

declare global {
  interface Window {
    lesserLegendsBoard: unknown;
  }
}

// For browser tests and debugging: where a hex is on screen, where the camera looks, what the board is marking as
// choices, and the one-shot effects of the last state it was sent.
window.lesserLegendsBoard = {
  /** The board is mounted and has the battle's first state. */
  isReady: () => board !== null && received,
  /** Frames the board has drawn. */
  frames: () => board?.stats.frames ?? 0,
  screenOf: (q: number, r: number) => board?.screenOf(q, r) ?? null,
  /** Where the top of a figure is on the screen, as last drawn, or null. */
  figureTop: (id: number) => board?.figureTop(id) ?? null,
  /** The screen pixels the board was told the panels cover, { left, right, top, bottom }. */
  inset: () => board?.inset() ?? null,
  view: () => board?.view() ?? null,
  highlights: () => state.highlights ?? [],
  figures: () => state.figs ?? [],
  fx: () => state.fx ?? [],
  /** The hexes the board marks with a ping, and whose hero pinged each. */
  pings: () => board?.pings() ?? [],
};
