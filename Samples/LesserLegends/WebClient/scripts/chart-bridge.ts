// The bridge between the home screen and the 3D sea chart (board/chart.ts, in board/board.js). The screen mounts the
// chart in an element with the chart's state, then sends the state as JSON whenever it changes; the chart reads the
// latest state on every frame. The chart is made once a page and kept while other screens show: a later mount shows
// the same chart again, which takes a frame instead of the second it takes to make one. index.html starts making it
// while .NET starts (prepare()). The chart draws no text: this bridge draws the ships' names, the battle badges and the
// islands' name plates over it in plain DOM, at the anchors the chart reports (labels()), and the flare, a notice of a
// player who waits for a partner. Only islands are picked, by a click on the island or its name plate, and the screen
// is told of a click on one (SeaChartView.OpenIsland), which opens the island's window (IslandWindow.razor). The state is SeaChartViewState (WebClient/Services/SeaChartState.cs): the
// chart's ChartState (board/chart-types.ts).
import {
  type ChartBattle,
  type ChartIsland,
  type ChartKind,
  type ChartLabel,
  type ChartShip,
  type ChartState,
  type SeaChart,
  createSeaChart,
  pageRenderConfig,
  prepareBoard,
} from './board/board.js';
import type { DotNetRef } from './dotnet.d.ts';
import { type Inset, insetFrom } from './inset.js';

/** A label to thin: its bottom middle (x, y), its size and its rank (thinLabels). */
export interface LabelItem {
  key: string;
  x: number;
  y: number;
  w: number;
  h: number;
  rank: number;
}

/** A screen box: left, right, top and bottom. */
interface Edges {
  l: number;
  r: number;
  t: number;
  b: number;
}

type Symbol = 'fight' | 'boss' | 'star' | 'flag';

// The chart, kept for the page once made, and the still moment it was made for (reduced motion can change).
let chart: SeaChart | null = null;
let madeStill: number | undefined;
// The chart being made, until it is, and the making prepare() started, which a mount does not report when it fails.
let making: Promise<SeaChart> | null = null;
let prepared: Promise<SeaChart> | null = null;
// How many charts this page has made.
let chartsMade = 0;
// Whether the chart is shown.
let showing = false;
let state: ChartState | null = null;
// Counts mounts, so a mount that finishes loading after a newer mount (or a dispose) does not show its chart.
let generation = 0;
// The element the chart is shown in.
let host: HTMLElement | null = null;
let overlay: HTMLElement | null = null;
let covers = '';
let observer: ResizeObserver | null = null;
let inset: Required<Inset> = { left: 0, right: 0, top: 0, bottom: 0 };
let frameRequest = 0;
// The labels shown, by `kind:id`, and the label list they were last drawn from.
const shown = new Map<string, HTMLElement>();
let drawnFrom: ChartLabel[] | null = null;
let dirty = true;
// The island last clicked, which the screen was told of, or null: for browser tests.
let picked: string | null = null;
// The screen's .NET object, which is told of a click on an island and of a press on the flare's Join.
let screen: DotNetRef | null = null;

// The labels' font, which app.css gives them too (.ll-chart-label): the overlay measures label widths with them, to
// leave out labels that would overlap.
const FONT = '700 12px system-ui, sans-serif';
// A label's padding and border on each side, and its height, in pixels.
const PAD = 7;
const LABEL_H = 20;
// An island's name plate: its font, the room on each side of its name for its seal, gaps, padding, border and arrow,
// half of the 68 px in all, and its height, the seal's, which stands on the plate's foot and out above its top
// (.ll-chart-label--island).
const ISLAND_FONT = "italic 800 17px 'Barlow Condensed', 'Arial Narrow', sans-serif";
const ISLAND_PAD = 34;
const ISLAND_H = 42;
const measure = document.createElement('canvas').getContext('2d')!;
const widths = new Map<string, number>();
// The size a label of each kind and text is laid out at, in whole pixels, read from the first element that shows it,
// so a label thinned out and shown again costs no layout. A label is placed by whole pixels from it, its bottom middle
// on its anchor: one centered by a percentage of a width with a fraction would stand between pixels, and its outlines
// would be drawn blurred.
const sizes = new Map<string, { w: number; h: number }>();
// A width measured before a web font loaded is the fallback's: measure again once one has.
document.fonts?.addEventListener('loadingdone', () => {
  widths.clear();
  sizes.clear();
  dirty = true;
});
function widthOf(text: string, font = FONT, pad = PAD) {
  const key = `${font}|${text}`;
  let width = widths.get(key);
  if (width === undefined) {
    measure.font = font;
    width = Math.ceil(measure.measureText(text).width) + 2 * pad;
    if (widths.size > 4000) widths.clear();
    widths.set(key, width);
  }
  return width;
}

/** The screen box of an item { x, y, w, h } whose (x, y) is its bottom middle. */
const boxOf = (item: { x: number; y: number; w: number; h: number }): Edges => ({
  l: item.x - item.w / 2,
  r: item.x + item.w / 2,
  t: item.y - item.h,
  b: item.y,
});
const overlaps = (a: Edges, b: Edges) => a.l < b.r && a.r > b.l && a.t < b.b && a.b > b.t;

/**
 * Which labels to show, so that they do not overlap. `items` are { key, x, y, w, h, rank }: (x, y) is the label's bottom
 * middle. A rank below 0 is always shown; the rest are taken in rank order, then in the order given, and a label that
 * would overlap one already taken is left out. So is one of rank above 0 that would overlap one of the boxes `covered`
 * (as boxOf gives): those of rank 0, the islands' name plates, are the islands' buttons, and stay under the box.
 * Returns the keys of the labels to show.
 */
export function thinLabels(items: LabelItem[], covered: Edges[] = []) {
  const order = items.map((item, index) => ({ item, index }));
  order.sort((a, b) => a.item.rank - b.item.rank || a.index - b.index);
  const taken: Edges[] = [];
  const keys = new Set<string>();
  for (const { item } of order) {
    const box = boxOf(item);
    if (item.rank >= 0 && taken.some((o) => overlaps(box, o))) continue;
    if (item.rank > 0 && covered.some((o) => overlaps(box, o))) continue;
    taken.push(box);
    keys.add(item.key);
  }
  return keys;
}

/** A battle badge's width and height in pixels. Matches .ll-chart-label--battle in app.css. */
const SYMBOL_SIZE = 30;
const symbol = (body: string) => `<svg viewBox="0 0 24 24" aria-hidden="true">${body}</svg>`;
// The seal of a locked island: a padlock over the level that opens it.
const LOCK = symbol(
  '<path d="M7 10V7a5 5 0 0 1 10 0v3h1.5v11h-13V10Zm2.5 0h5V7a2.5 2.5 0 0 0-5 0Z"/>',
);
/**
 * A battle's badge shows one symbol and no words: crossed swords while it runs, a crown while King Braggas is on its
 * island, and once it has ended a star in its tier's color (marble for none) where it was won, or a flag where it was lost. The round, the score and
 * the party are in the window of the battle's island.
 */
const SYMBOLS: Record<Symbol, string> = {
  fight: symbol(
    '<path d="M5 4.5 17 16.5M19 4.5 7 16.5M13.8 18.6l4.8-4.8M10.2 18.6l-4.8-4.8M17 16.5l2.8 2.8M7 16.5l-2.8 2.8"/>',
  ),
  boss: symbol('<path class="fill" d="M4 18V7.5l4.6 4L12 5l3.4 6.5 4.6-4V18Z"/>'),
  star: symbol(
    '<path class="fill" d="m12 2.8 2.7 5.9 6.4.7-4.8 4.3 1.4 6.3-5.7-3.3L6.3 20l1.4-6.3L2.9 9.4l6.4-.7Z"/>',
  ),
  flag: symbol('<path class="fill" d="M7.5 4.5h10.5l-3 3.4 3 3.4H7.5Z"/><path d="M7.5 3.5v17"/>'),
};
/** What each symbol says to a reader who cannot see it. */
const SYMBOL_WORDS: Record<Symbol, string> = {
  fight: 'Battle',
  boss: 'Battle with King Braggas',
  star: 'Battle won',
  flag: 'Battle lost',
};
/** The symbol a battle's badge shows. */
const symbolOf = (battle: ChartBattle): Symbol =>
  !battle.ended ? (battle.boss ? 'boss' : 'fight') : battle.won ? 'star' : 'flag';

/**
 * Other players' ships that search for a partner, the one that has waited longest (least time left) first, worked out
 * once for each state. The queue pairs the next search with the first.
 */
let waitersFor: ChartState | null = null;
let waiting: ChartState['ships'] = [];
function waiters() {
  if (waitersFor !== state) {
    waitersFor = state;
    waiting = (state?.ships ?? [])
      .filter((ship) => ship.state === 'searching' && ship.id !== state!.me)
      .sort((a, b) => (a.searchLeft ?? 0) - (b.searchLeft ?? 0));
  }
  return waiting;
}
/** The state's ships, battles and islands by id, for the state they were last asked of. */
let byId: {
  of: ChartState;
  ships: Map<string, ChartShip>;
  battles: Map<string, ChartBattle>;
  islands: Map<string, ChartIsland>;
} | null = null;
function index() {
  if (!state) return null;
  if (byId?.of !== state) {
    const keyed = <T extends { id: string }>(list: T[]) => new Map(list.map((x) => [x.id, x]));
    byId = {
      of: state,
      ships: keyed(state.ships),
      battles: keyed(state.battles),
      islands: keyed(state.islands),
    };
  }
  return byId;
}
const shipOf = (id: string | null | undefined) => index()?.ships.get(id ?? '') ?? null;
const battleOf = (id: string) => index()?.battles.get(id) ?? null;
const islandOf = (id: string) => index()?.islands.get(id) ?? null;
/**
 * Fill an island's name plate: its seal, with the level the island needs under a padlock while it is locked or under
 * LV, then its name.
 */
function fillPlate(el: HTMLElement, island: ChartIsland) {
  const seal = document.createElement('span');
  seal.className = 'll-chart-label__seal';
  seal.setAttribute('aria-hidden', 'true');
  seal.innerHTML = `${island.locked ? LOCK : '<small>LV</small>'}<b>${island.level}</b>`;
  const name = document.createElement('span');
  name.className = 'll-chart-label__name';
  name.textContent = island.name;
  el.replaceChildren(seal, name);
}

/**
 * The rank of a label for thinLabels. Always shown: the player's own ship and battle, and the ship of the partner the
 * player's search found. Then the islands' name plates, which stand clear of the battles' banners, off the shore,
 * then the battles, then the other
 * ships, each led by those already shown, so labels do not flicker as things move. A sailing ship of another player
 * has no label: its anchor moves every frame.
 */
function rankOf(label: ChartLabel, key: string, myBattle: string | null) {
  if (label.kind === 'ship') {
    if (label.id === state!.me || label.id === state!.search?.partner) return -1;
    if (label.moving) return null;
    return shown.has(key) ? 3 : 4;
  }
  if (label.kind === 'island') return 0;
  if (label.id === myBattle) return -1;
  return shown.has(key) ? 1 : 2;
}

function drawLabels() {
  frameRequest = requestAnimationFrame(drawLabels);
  if (!chart || !state) return;
  if (!host!.hasAttribute('data-ready') && chart.stats.frames > 0) {
    host!.setAttribute('data-ready', '');
    // The chart is on screen: now the battle board's programs can compile, without making the chart wait. One that fails
    // is tried again by the next battle, which reports the failure.
    setTimeout(() => prepareBoard().catch(() => {}), 100);
  }
  const labels = chart.labels();
  if (labels === drawnFrom && !dirty) return;
  drawnFrom = labels;
  dirty = false;
  const box = overlay!.getBoundingClientRect();
  const myBattle = shipOf(state.me)?.battle ?? null;
  const waiter = flareWaiter();
  if (waiter) openFlare(waiter);
  else closeFlare();
  const spot = waiter ? flareAnchor(labels, waiter, box) : null;
  const items: LabelItem[] = [];
  const byKey = new Map<
    string,
    {
      label: ChartLabel;
      text: string;
      battle: ChartBattle | null;
      island: ChartIsland | null;
      x: number;
      y: number;
    }
  >();
  for (const label of labels) {
    if (!label.visible) continue;
    // The flare names the waiting player, in place of their ship's own label.
    if (spot && label === spot.label) continue;
    const key = `${label.kind}:${label.id}`;
    const x = label.x - box.left;
    const y = label.y - box.top;
    const rank = rankOf(label, key, myBattle);
    if (rank === null) continue;
    // A ship's label is its player's name, "You" on the player's own, a battle's is its symbol, and an island's name
    // plate is its seal and its name, which change with the level and the lock. One the state does not have has no
    // label.
    const battle = label.kind === 'battle' ? battleOf(label.id) : null;
    const island = label.kind === 'island' ? islandOf(label.id) : null;
    const text =
      label.kind === 'battle'
        ? battle
          ? symbolOf(battle)
          : null
        : label.kind === 'island'
          ? island && `${island.locked ? 'locked ' : ''}${island.level} ${island.name}`
          : label.id === state.me
            ? 'You'
            : (shipOf(label.id)?.name ?? null);
    if (text === null) continue;
    items.push({
      key,
      x,
      y,
      // The plate's text is upper case (app.css), so it is measured so.
      w: battle
        ? SYMBOL_SIZE
        : island
          ? widthOf(island.name.toUpperCase(), ISLAND_FONT, ISLAND_PAD)
          : widthOf(text),
      h: battle ? SYMBOL_SIZE : island ? ISLAND_H : LABEL_H,
      rank,
    });
    byKey.set(key, { label, text, battle, island, x, y });
  }
  // The flare is placed before the labels are thinned, clear of the ones always shown, the battles' badges and the
  // islands' name plates where it can be, and a label it would still cover is left out, but for a name plate, which
  // stays under it (app.css), so the flare's Join stays pressable.
  const keep = thinLabels(items, waiter ? [placeFlare(spot, box, items)] : []);
  const placed: [HTMLElement, string, number, number][] = [];
  for (const key of keep) {
    const { label, text, battle, island, x, y } = byKey.get(key)!;
    let el = shown.get(key);
    if (!el) {
      // An island's name plate is a button that opens the island's window, as a click on the island does.
      el = document.createElement(island ? 'button' : 'div');
      el.className = `ll-chart-label ll-chart-label--${label.kind}`;
      el.dataset.key = key;
      if (battle) el.setAttribute('role', 'img');
      if (island) {
        const id = label.id;
        (el as HTMLButtonElement).type = 'button';
        el.dataset.testid = `island-${id}`;
        el.addEventListener('click', () => onPick('island', id));
      }
      overlay!.append(el);
      shown.set(key, el);
    }
    if (island) {
      if (el.dataset.says !== text) {
        el.dataset.says = text;
        fillPlate(el, island);
      }
      el.classList.toggle('ll-chart-label--locked', island.locked);
    } else if (!battle) {
      if (el.textContent !== text) el.textContent = text;
    } else {
      if (el.dataset.symbol !== text) {
        el.dataset.symbol = text;
        el.innerHTML = SYMBOLS[text as Symbol];
        el.setAttribute('aria-label', SYMBOL_WORDS[text as Symbol]);
      }
      if (el.dataset.tier !== battle.tier) el.dataset.tier = battle.tier;
    }
    el.classList.toggle(
      'll-chart-label--me',
      label.kind === 'ship' ? label.id === state.me : label.id === myBattle,
    );
    el.classList.toggle(
      'll-chart-label--partner',
      label.kind === 'ship' && label.id === state.search?.partner,
    );
    placed.push([el, `${label.kind}|${text}`, x, y]);
  }
  // Read the sizes not known yet first, then place, so the page lays out at most once.
  for (const [el, size] of placed)
    if (!sizes.has(size)) sizes.set(size, { w: el.offsetWidth, h: el.offsetHeight });
  for (const [el, size, x, y] of placed) {
    const { w, h } = sizes.get(size)!;
    el.style.transform = `translate(${Math.round(x - w / 2)}px, ${Math.round(y - h)}px)`;
  }
  for (const [key, el] of shown) {
    if (keep.has(key)) continue;
    el.remove();
    shown.delete(key);
  }
}

function line(text: string, className?: string) {
  const el = document.createElement('div');
  if (className) el.className = className;
  el.textContent = text;
  return el;
}

/** Tell the screen to start a battle on an island. Returns false when no screen is mounted to tell. */
function playIsland(island: string, solo: boolean) {
  if (!screen) return false;
  screen
    .invokeMethodAsync('PlayIsland', island, solo)
    .catch((e) => console.warn(`The battle could not be started from the chart: ${String(e)}`));
  return true;
}

/**
 * The flare: a notice, while the player is in port, that another player waits for a partner, with a button that joins
 * them. It names the one the queue would pair the player with, who has waited longest. A player whose own search is
 * under way is not shown it, also before the chart has heard of that search.
 *
 * It is a speech balloon over the island the player waits at, its tail pointing down at the place their ship lies at
 * off that island, or outside the port for a player who asked for any island. It stands there from the start, while
 * the ship still sails there, and follows the place as the camera moves. Where the place is not on screen in the part
 * of the chart the panels leave free, or the chart has not drawn it, the flare stands at the top of that part
 * instead, with no tail.
 */
let flare: HTMLElement | null = null;
let flareSays: string | null = null;
// The flare's size in pixels, measured when it is made and kept by a ResizeObserver, as when its font loads or the
// chart's size changes its width, so following the ship reads no layout.
let flareSize: { w: number; h: number } | null = null;
let flareSizer: ResizeObserver | null = null;
// The position last written, so a frame that moves nothing writes no style, and where the tail's tip points, in overlay
// pixels, or null without a tail: for browser tests.
let flareAt: string | null = null;
let flareTip: { x: number; y: number } | null = null;
// Which of placeFlare's places over the ship the flare took last, which it keeps while that place stays clear.
let flareSide = 0;
// The tail's height below the box, and how close to the box's ends its tip may come.
const TAIL_H = 22;
const TAIL_END = 22;
// The gap kept between the flare and the edges of the part of the chart the panels leave free.
const EDGE = 8;

/** The ship the flare names, or null when no flare shows. */
function flareWaiter() {
  return !state?.search && shipOf(state?.me)?.state === 'port' ? (waiters()[0] ?? null) : null;
}

/**
 * Where the flare's tail points, in overlay pixels: the waiting ship's place off the island it waits at, or outside the
 * port, where its label goes once it lies there (the label's `rest`). The ship sails in under it, so the place holds
 * still and Join with it. Null when that place is off screen, or outside the part of the chart the panels leave free,
 * or without room above it there for the flare. `label` is the ship's label, which the flare takes the place of.
 */
function flareAnchor(labels: ChartLabel[], waiter: ChartShip, box: DOMRect) {
  const label = labels.find((l) => l.kind === 'ship' && l.id === waiter.id);
  if (!label?.rest?.visible) return null;
  const x = label.rest.x - box.left;
  const y = label.rest.y - box.top;
  const inside = x >= inset.left && x <= box.width - inset.right && y <= box.height - inset.bottom;
  return inside && y - TAIL_H - flareSize!.h >= inset.top + EDGE ? { label, x, y } : null;
}

/** Make the flare's element for a waiter, or keep the one that already says the same. */
function openFlare(waiter: ChartShip) {
  const says = `${waiter.id}|${waiter.name}|${waiter.island ?? ''}`;
  if (says === flareSays) return;
  closeFlare();
  flare = document.createElement('div');
  flare.className = 'll-chart-flare';
  flare.setAttribute('role', 'status');
  flare.dataset.testid = 'chart-flare';
  const island = waiter.island ? islandOf(waiter.island) : null;
  const join = document.createElement('button');
  join.type = 'button';
  join.className = 'll-chart-flare__join';
  join.dataset.testid = 'chart-join';
  join.textContent = 'Join';
  join.addEventListener('click', () => {
    // The chart may have heard since that the wait ended: then there is nobody to join.
    if (shipOf(waiter.id)?.state !== 'searching') return;
    screen
      ?.invokeMethodAsync('JoinPartner', waiter.island ?? '')
      .catch((e) => console.warn(`The partner could not be joined from the chart: ${String(e)}`));
  });
  // The balloon stands at the island, so it names only the player. A screen reader, which does not see where it
  // stands, is told the island too.
  const words = line(`${waiter.name} is looking for a partner`);
  if (island)
    words.append(
      Object.assign(document.createElement('span'), {
        className: 'll-sr-only',
        textContent: ` at ${island.name}`,
      }),
    );
  flare.append(words, join);
  overlay!.append(flare);
  flareSays = says;
  flareSize = { w: flare.offsetWidth, h: flare.offsetHeight };
  flareSizer = new ResizeObserver(([entry]) => {
    const size = entry!.borderBoxSize[0]!;
    flareSize = { w: size.inlineSize, h: size.blockSize };
    dirty = true;
  });
  flareSizer.observe(flare);
}

/**
 * Place the open flare: over the waiting place `spot` (from flareAnchor), or at the top of the free part of the chart for
 * null. `items` are the labels to thin, of which the flare keeps clear where it can. Returns the flare's box, as
 * boxOf gives, for thinLabels to leave clear.
 */
function placeFlare(
  spot: { label: ChartLabel; x: number; y: number } | null,
  box: DOMRect,
  items: LabelItem[],
) {
  const { w, h } = flareSize!;
  // Kept whole inside the part of the chart the panels leave free, or inside the chart where that part is narrower.
  const free = { left: inset.left + EDGE, right: box.width - inset.right - EDGE };
  const within = free.right - free.left >= w ? free : { left: EDGE, right: box.width - EDGE };
  const clampLeft = (left: number) =>
    Math.round(Math.max(within.left, Math.min(left, within.right - w)));
  if (!spot) {
    const left = clampLeft((free.left + free.right - w) / 2);
    const top = Math.round(inset.top + 12);
    moveFlare(left, top, null, 0);
    return { l: left, r: left + w, t: top, b: top + h };
  }
  // Centered over the place, or else beside it to the left or the right with the tail near the box's end, whichever
  // covers no label always shown, no battle's badge and no island's name plate, which is a button.
  const top = Math.round(spot.y - TAIL_H - h);
  const at = (left: number) => ({ l: left, r: left + w, t: top, b: top + h + TAIL_H });
  const guarded = items.filter((item) => item.rank < 0 || !item.key.startsWith('ship:')).map(boxOf);
  const options = [spot.x - w / 2, spot.x - w + TAIL_END, spot.x - TAIL_END].map(clampLeft);
  const clear = (side: number) => !guarded.some((o) => overlaps(at(options[side]!), o));
  if (!clear(flareSide)) flareSide = Math.max(0, [0, 1, 2].findIndex(clear));
  const left = options[flareSide]!;
  // Where the box is pushed aside so far that the tail cannot leave its bottom edge over the place, the tail leans.
  const tail = Math.round(Math.max(TAIL_END, Math.min(spot.x - left, w - TAIL_END)));
  moveFlare(left, top, tail, Math.round(spot.x - left - tail));
  return at(left);
}

/** Write the flare's position and its tail's, `tail` null for none, only when they changed. */
function moveFlare(left: number, top: number, tail: number | null, lean: number) {
  const at = `${left}|${top}|${tail}|${lean}`;
  if (at === flareAt) return;
  flareAt = at;
  flareTip = tail === null ? null : { x: left + tail + lean, y: top + flareSize!.h + TAIL_H };
  // The translate property, so the script writes no layout property; it applies after the box's tilt.
  flare!.style.translate = `${left}px ${top}px`;
  if (tail === null) {
    flare!.removeAttribute('data-tail');
    return;
  }
  flare!.dataset.tail = '';
  flare!.style.setProperty('--tail-x', `${tail}px`);
  flare!.style.setProperty('--tail-skew', `${Math.atan2(lean, TAIL_H).toFixed(4)}rad`);
}

function closeFlare() {
  flareSizer?.disconnect();
  flare?.remove();
  flare = null;
  flareSays = flareAt = flareTip = flareSize = flareSizer = null;
  flareSide = 0;
}

function splitKey(key: string) {
  const at = key.indexOf(':');
  return [key.slice(0, at), key.slice(at + 1)];
}

/** The elements matching `covers`, or none when no selector was given. */
const coverEls = (): Element[] => (covers ? [...document.querySelectorAll(covers)] : []);

/**
 * Whether the browser reports an element under CSS zoom at the size it shows, as Chromium does from version 128.
 * WebKit and older Chromium report it in the element's own zoomed pixels, smaller than it shows by its zoom. A probe
 * with a known zoom tells the two apart, once.
 */
let rectsShowZoom: boolean | null = null;
function rectsShowZoomed() {
  if (rectsShowZoom === null) {
    const probe = document.createElement('div');
    probe.style.cssText =
      'position: absolute; visibility: hidden; width: 100px; height: 1px; zoom: 0.5';
    document.body.append(probe);
    rectsShowZoom = probe.getBoundingClientRect().width < 75;
    probe.remove();
  }
  return rectsShowZoom;
}

/**
 * The element's box on the screen, in screen pixels. The home screen's panel is scaled with CSS zoom
 * (--home-scale, app.css), which a browser that reports zoomed pixels has to be corrected for.
 */
function screenRect(el: Element) {
  const rect = el.getBoundingClientRect();
  const zoom = parseFloat(getComputedStyle(el).zoom) || 1;
  if (zoom === 1 || rectsShowZoomed()) return rect;
  return {
    left: rect.left * zoom,
    top: rect.top * zoom,
    right: rect.right * zoom,
    bottom: rect.bottom * zoom,
    width: rect.width * zoom,
    height: rect.height * zoom,
  };
}

/** The screen pixels the panels matching `covers` hide of the chart's element, on each side. */
function insetOf() {
  return insetFrom(host!.getBoundingClientRect(), coverEls().map(screenRect));
}

function updateInset() {
  const next = insetOf();
  if (
    next.left === inset.left &&
    next.right === inset.right &&
    next.top === inset.top &&
    next.bottom === inset.bottom
  )
    return;
  inset = next;
  chart?.setInset(inset);
  dirty = true;
}

const chartOff = () => new URLSearchParams(location.search).get('chart') === 'off';

/** The chart's features on this page (board/render-config.ts), and the still moment it shows, if any. */
function look() {
  const features = pageRenderConfig().chart;
  const still =
    features.onDemand || matchMedia('(prefers-reduced-motion: reduce)').matches ? 3 : undefined;
  return { features, still };
}

/**
 * Starts making the chart, which is kept for the page once made, and returns `making`. A chart that could not be made
 * leaves chart null.
 */
function make() {
  const { features, still } = look();
  madeStill = still;
  chartsMade++;
  making = createSeaChart({
    ...features,
    // Null until the first mount, which the chart draws as no state.
    getState: () => state as ChartState,
    onPick,
    pickable: ['island'],
    still,
  })
    .then((made) => (chart = made))
    .finally(() => (making = null));
  return making;
}

/**
 * Start making the chart before the home screen mounts it: index.html calls this while .NET starts, so the chart's art
 * is read, its scene made and its programs compiled by the time the first mount shows it. Before a mount there is no
 * state: the chart is made with the islands baked into the build (board/chart-ground.ts), which the first mount keeps
 * when they are the state's. A chart that could not be made is made again by the first mount, also one that was waiting
 * for it, and the mount reports why that one failed.
 */
export function prepare() {
  if (chartOff() || chart || making) return;
  prepared = make();
  prepared.catch(() => {});
}

/**
 * Show the chart in an element, with the state as JSON. `overlayEl` is the element the labels go in, laid
 * over the chart, and `coversSelector` selects the panels over it, which the chart frames the sea around. The first
 * mount of a page shows the chart prepare() made, or makes it; later ones show the same chart again, started over from
 * the state. `screenRef` is the screen's .NET object, which is told of a click on an island.
 * Returns false when the chart could not be drawn, as without WebGL.
 *
 * `?renderer=lite` on the page URL draws the chart without its finish, outlines or shadows, as one still moment
 * drawn again only when something changes: browser tests use it, because with software WebGL the page's main thread
 * waits on every frame drawn, for a few hundred milliseconds on a canvas this size. A player who asks for reduced
 * motion gets one still moment too, which changes jump into. `?chart=off` leaves the chart out, and the screen's
 * backdrop shows instead: browser tests that do not test the chart use it, because building the chart costs a page
 * about two seconds of work in software WebGL. The screen is kept even then, for window.lesserLegendsChart.play.
 */
export async function mount(
  hostEl: HTMLElement,
  overlayEl: HTMLElement,
  coversSelector: string,
  json: string,
  screenRef: DotNetRef | null | undefined,
) {
  dispose();
  const mine = ++generation;
  screen = screenRef ?? null;
  // Without the chart, the board's programs are compiled when the first battle opens: browser tests that never open
  // one do not pay for them.
  if (chartOff()) return false;
  host = hostEl;
  overlay = overlayEl;
  covers = coversSelector;
  state = JSON.parse(json);
  inset = insetOf();
  const { still } = look();
  try {
    // A chart that cannot show this mount is made again, also when it was made by prepare() or for an earlier mount
    // while this one waited: one made for another still moment or without one of the state's islands. A lost context
    // needs no new chart: the chart draws itself again once the context is back (chart.ts).
    for (;;) {
      if (chart && (madeStill !== still || !chart.fits(state!))) {
        chart.dispose();
        chart = null;
      }
      if (chart) break;
      // A mount that comes while the chart is being made, by prepare() or by an earlier mount, waits for the same chart.
      // When prepare()'s chart could not be made, the mount makes one itself, and reports that one's failure.
      const waited = making ?? make();
      try {
        await waited;
      } catch (e) {
        if (waited !== prepared) throw e;
      }
      // A mount that closed meanwhile leaves the chart off the page, for the next one.
      if (mine !== generation || !host?.isConnected) return false;
    }
    chart.show(host, inset);
  } catch (e) {
    console.warn(`The sea chart could not be drawn: ${String(e)}`);
    return false;
  }
  showing = true;
  observer = new ResizeObserver(updateInset);
  observer.observe(host);
  for (const el of coverEls()) observer.observe(el);
  dirty = true;
  frameRequest = requestAnimationFrame(drawLabels);
  return true;
}

/** Tell the screen an island was clicked, which opens the island's window (SeaChartView.OpenIsland). */
function onPick(kind: ChartKind, id: string) {
  if (kind !== 'island' || !screen) return;
  picked = id;
  screen
    .invokeMethodAsync('OpenIsland', id)
    .catch((e) => console.warn(`The island could not be opened from the chart: ${String(e)}`));
}

/** Replace the state the chart draws. */
export function setState(json: string) {
  const was = state?.enter ?? null;
  state = JSON.parse(json) as ChartState;
  dirty = true;
  if (state.enter && state.enter !== was) markEntry();
}

/**
 * Where the camera's flight to a battle's island ends on screen, as --entry-x and --entry-y on the page, in client
 * pixels: the middle of the part of the chart the panels leave free. The battle's entrance closes its cover there
 * (app.css, .ll-cover), and without them it closes on the middle of the screen.
 */
function markEntry() {
  if (!host) return;
  const box = host.getBoundingClientRect();
  const root = document.documentElement.style;
  root.setProperty(
    '--entry-x',
    `${Math.round(box.left + inset.left + (box.width - inset.left - inset.right) / 2)}px`,
  );
  root.setProperty(
    '--entry-y',
    `${Math.round(box.top + inset.top + (box.height - inset.top - inset.bottom) / 2)}px`,
  );
}

/** Whether the chart is shown and drawn in motion, so a battle's entrance can fly its camera in. */
export function moves() {
  return showing && madeStill === undefined;
}

/** Take the chart off the page, and keep it for the next mount. */
export function dispose() {
  generation++;
  cancelAnimationFrame(frameRequest);
  observer?.disconnect();
  observer = null;
  if (showing) chart?.hide();
  showing = false;
  for (const el of shown.values()) el.remove();
  shown.clear();
  closeFlare();
  drawnFrom = null;
  picked = null;
  host = overlay = null;
  screen = null;
}

declare global {
  interface Window {
    lesserLegendsChart: unknown;
  }
}

// For browser tests and debugging: what the chart is drawing, where, and which labels show.
window.lesserLegendsChart = {
  isReady: () => showing && (chart?.stats.frames ?? 0) > 0,
  /** How many charts this page has made: one, unless a mount needed another (for another still moment or island). */
  made: () => chartsMade,
  me: () => state?.me ?? null,
  ships: () => state?.ships ?? [],
  battles: () => state?.battles ?? [],
  screenOf: (kind: ChartKind, id: string) => chart?.screenOf(kind, id) ?? null,
  /** Where a click picks a ship, battle or island, in client pixels, or null. */
  pickPointOf: (kind: ChartKind, id: string) => chart?.pickPointOf(kind, id) ?? null,
  /** The labels shown, as { kind, id, text }. */
  labels: () =>
    [...shown.entries()].map(([key, el]) => {
      const [kind, id] = splitKey(key);
      return { kind, id, text: el.dataset.symbol ?? el.textContent };
    }),
  /** The symbol a battle's badge shows. */
  symbolOf,
  /** The island last clicked, which the screen was told of, or null. */
  picked: () => picked,
  /** Report a click on an island, as the chart does: the screen opens its window. Only islands are picked. */
  pick: (kind: ChartKind, id: string) => onPick(kind, id),
  /**
   * Start a battle on an island as the island window's Play (`solo` false) or Play solo does. It works with `?chart=off` too,
   * which is how browser tests that leave the chart out start a battle. Returns false before the home screen has
   * mounted the chart.
   */
  play: (island: string, solo: boolean) => playIsland(island, solo),
  thinLabels: (items: LabelItem[], covered: Edges[] = []) => [...thinLabels(items, covered)],
  /** Where the flare's tail points, in client pixels, or null when the flare has no tail or there is no flare. */
  flareTip: () => {
    const box = overlay?.getBoundingClientRect();
    return flareTip && box ? { x: box.left + flareTip.x, y: box.top + flareTip.y } : null;
  },
  insetFrom,
};
