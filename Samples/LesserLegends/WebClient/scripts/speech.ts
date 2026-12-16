// What a hero says on the battle board: the word of a ping ("Attack!", "Help!", "Here!") in a speech balloon over the
// hero who pinged, for as long as the board marks the hex (docs/design/pings-and-signals.md). The balloons are plain DOM in the
// battle screen's speech layer (.ll-speech-layer, BattleScreen.razor). Each frame the board draws, board-bridge.js
// matches them to the board's pings and moves them over their heroes, as it moves the name tags.
import type { BoardPing } from './board/board.js';

/** The tail's height below the balloon, in pixels, and how close to the balloon's ends it may leave it. */
export const TAIL_H = 16;
export const TAIL_END = 16;
/** The space kept between two balloons. */
export const GAP = 6;
/** The longest a tail may grow to reach its hero from a balloon pushed up, and the shortest it is drawn at all. */
const MAX_REACH = TAIL_H * 4;
const MIN_REACH = 6;

/** A balloon's point, `{ x, y }`, and its size, `{ w, h }`. */
export interface SpeechItem {
  x: number;
  y: number;
  w: number;
  h: number;
}

/** A box in the layer's pixels. */
export interface Area {
  left: number;
  top: number;
  right: number;
  bottom: number;
}

/** Where a balloon stands (layOut). */
export interface Placed {
  left: number;
  top: number;
  tail: number;
  lean: number;
  reach: number;
}

type Balloon = SpeechItem & { left: number; top: number };

/** A ping as the board lists it (board.pings()). */
type Ping = Pick<BoardPing, 'id' | 'fig' | 'who' | 'txt' | 'age'>;

/** A balloon showing. */
interface Shown {
  id: number;
  el: HTMLElement;
  w: number;
  h: number;
  age: number;
  placed: string | null;
  delay: string | null;
}

const meet = (a: Balloon, b: Balloon) =>
  a.left < b.left + b.w + GAP &&
  b.left < a.left + a.w + GAP &&
  a.top < b.top + b.h + GAP &&
  b.top < a.top + a.h + GAP;

/**
 * Where each balloon stands. `items` are the points the tails point at, `{ x, y }`, with each balloon's size, `{ w, h }`;
 * `area` is the box the balloons stay in, `{ left, top, right, bottom }`, all in the same pixels. A balloon stands
 * centered over its point with its tail's tip on it. One pushed by the area's edges, or apart from another it would meet,
 * keeps its tail over its point where it can and leans and stretches the tail to reach it where it cannot. Two that
 * meet stand side by side, or where the area leaves no room for that, one above the other, or below where there is no
 * room above. Returns for each `{ left, top, tail, lean, reach }`: the balloon's top-left corner, where its tail leaves
 * its bottom edge from its left edge, how far the tail's tip leans from there, and how far below the balloon the tip
 * is, 0 for a balloon pushed down onto its point, which has no tail.
 */
export function layOut(items: SpeechItem[], area: Area): Placed[] {
  const boxes = items.map(({ x, y, w, h }): Balloon => ({
    x,
    y,
    w,
    h,
    left: x - w / 2,
    top: y - TAIL_H - h,
  }));
  const keepIn = (b: Balloon) => {
    b.left = Math.max(area.left, Math.min(b.left, area.right - b.w));
    b.top = Math.max(area.top, Math.min(b.top, area.bottom - b.h));
  };
  boxes.forEach(keepIn);
  const byX = [...boxes].sort((a, b) => a.x - b.x);
  for (let i = 0; i < byX.length; i++)
    for (let j = i + 1; j < byX.length; j++) {
      const a = byX[i]!;
      const b = byX[j]!;
      if (!meet(a, b)) continue;
      // Apart by half the overlap each, and what an edge keeps one from taking, the other takes.
      const push = (a.left + a.w + GAP - b.left) / 2;
      a.left -= push;
      b.left += push;
      keepIn(a);
      keepIn(b);
      a.left = Math.min(a.left, b.left - GAP - a.w);
      keepIn(a);
      b.left = Math.max(b.left, a.left + a.w + GAP);
      keepIn(b);
      if (!meet(a, b)) continue;
      const [upper, lower] = a.top <= b.top ? [a, b] : [b, a];
      if (lower.top - GAP - upper.h >= area.top) upper.top = lower.top - GAP - upper.h;
      else lower.top = upper.top + upper.h + GAP;
      keepIn(upper);
      keepIn(lower);
    }
  return boxes.map((b) => {
    const left = Math.round(b.left);
    const top = Math.round(b.top);
    let reach = Math.round(Math.min(b.y - top - b.h, MAX_REACH));
    if (reach < MIN_REACH) reach = 0;
    const tail = Math.round(Math.max(TAIL_END, Math.min(b.x - left, b.w - TAIL_END)));
    const maxLean = reach * 1.5;
    const lean = Math.round(Math.max(-maxLean, Math.min(b.x - left - tail, maxLean)));
    return { left, top, tail, lean, reach };
  });
}

// The balloons showing, by the figure id of the hero who speaks: { id, el, w, h, age, placed, delay }. `id` and `age`
// are the ping's, and `placed` and `delay` what was last written.
const shown = new Map<number, Shown>();

/** Whether the hero with figure id `fig` has a balloon showing. */
export const speaks = (fig: number) => shown.has(fig);

/**
 * Show a balloon in `layer` for each hero with a ping on the board, `pings` as the board lists them (board.pings()),
 * saying its newest ping's word, and take away the balloons whose pings the board has ended. A balloon lasts as long
 * as the board marks its ping. Returns whether a balloon shows.
 */
export function hearPings(layer: Element | undefined, pings: readonly Ping[]) {
  if (!pings.length && !shown.size) return false;
  // With no layer, as once the battle screen shows its end, no balloon shows.
  if (!layer) {
    silenceAll();
    return false;
  }
  const newest = new Map<number, Ping>();
  for (const p of pings) newest.set(p.fig, p);
  for (const [fig, s] of shown) {
    const p = newest.get(fig);
    if (p?.id === s.id) s.age = p.age;
    else {
      s.el.remove();
      shown.delete(fig);
    }
  }
  for (const [fig, p] of newest) if (!shown.has(fig)) speak(layer, p);
  return shown.size > 0;
}

function speak(layer: Element, { id, fig, who, txt, age }: Ping) {
  const el = document.createElement('div');
  el.className = 'll-speech';
  el.dataset.hero = who;
  el.dataset.testid = `speech-${fig}`;
  el.setAttribute('aria-hidden', 'true');
  const word = document.createElement('span');
  word.textContent = txt;
  el.append(word);
  layer.append(el);
  shown.set(fig, { id, el, w: el.offsetWidth, h: el.offsetHeight, age, placed: null, delay: null });
}

/** Take every balloon away, for a board that goes. */
export function silenceAll() {
  for (const s of shown.values()) s.el.remove();
  shown.clear();
}

/**
 * Put each balloon over its hero as the board last drew it, inside `area` (layOut), and hide one whose hero is not
 * drawn. `topOf(fig)` is the point over the hero's head in the layer's pixels, or null; `area` is in the same pixels.
 */
export function placeSpeech(topOf: (fig: number) => { x: number; y: number } | null, area: Area) {
  const placed: (SpeechItem & { s: Shown })[] = [];
  for (const [fig, s] of shown) {
    const at = topOf(fig);
    if (at) placed.push({ s, x: at.x, y: at.y, w: s.w, h: s.h });
    else if (s.placed !== '') {
      s.placed = '';
      s.el.style.visibility = 'hidden';
    }
  }
  layOut(placed, area).forEach(({ left, top, tail, lean, reach }, i) => {
    const { s } = placed[i]!;
    // The pop and the fade (app.css) are a paused animation one second long, held at the ping's age, as the board
    // counts it from 0 to 1, so the balloon fades as the board's mark does.
    const delay = `${(-s.age).toFixed(2)}s`;
    if (s.delay !== delay) {
      s.delay = delay;
      s.el.style.animationDelay = delay;
    }
    const place = `${left}|${top}|${tail}|${lean}|${reach}`;
    // A hero that stands still costs no style writes.
    if (s.placed === place) return;
    s.placed = place;
    s.el.style.translate = `${left}px ${top}px`;
    s.el.toggleAttribute('data-tail', reach > 0);
    s.el.style.setProperty('--tail-x', `${tail}px`);
    s.el.style.setProperty('--tail-tip', `${tail + lean}px`);
    s.el.style.setProperty('--tail-h', `${reach}px`);
    s.el.style.setProperty('--tail-skew', `${reach ? Math.atan2(lean, reach).toFixed(4) : 0}rad`);
    s.el.style.visibility = 'visible';
  });
}
