// The hand's motion on the battle screen (BattleScreen.razor, HandFan.razor): what the page does between Blazor's
// renders, where a round trip through .NET per pointer move would be too slow.
//
// - A card can be dragged. It follows the pointer as a lifted copy, leaning with its speed, and the card in the fan
//   leaves a gap. Let go above the hand, a card that can be played is played (OnCardDropped); otherwise it flies back.
//   A drag is never also a click, and a click on a card that cannot be played shakes it.
// - A raised card under a mouse turns toward the pointer, with a glare that follows it.
// - The card a mouse rests on, or the card dragged, is told to the screen (OnCardRaised), which shows it to a partner.
// - A card played flies from where it was, in the fan or under the pointer, to its place in play, and lands with a slam
//   and a burst behind it. When it leaves play,
//   it flies to the discard or exhausted pile it went to, and a reshuffle sends card backs from the discard pile to the
//   draw pile.
// - A card drawn flies in from the draw pile.
//
// It reads what happened from the page: the cards marked data-card in the fan and in play, and the piles' counts. Its
// own state on Blazor's elements is in data- attributes and inline custom properties, which Blazor's renders leave
// alone, and its copies are its own elements, which Blazor does not know. With reduced motion it only drags.

import type { DotNetRef } from './dotnet.d.ts';
import {
  type Box,
  type PileCounts,
  type Size,
  type Tilt,
  dragTilt,
  flightKeyframes,
  hoverTilt,
  isDrag,
  isPlayDrop,
  pileChange,
  toLocal,
} from './hand-motion-math.js';

/** The upright card: no lean. */
const UPRIGHT = { sway: 0, tiltX: 0, tiltY: 0 };
/** How long after a press on a card its play counts as that press's, to fly the card from where it was pressed. */
const PRESS_FRESH_MS = 1500;
/**
 * How long a dropped card whose play was sent waits for it to show before it flies back, as when the host refused it:
 * longer than BattleService waits for an answer.
 */
const DROP_WAIT_MS = 4000;
/** How long after a drag ends its click may still come. A tap's click comes after the release, in a later task. */
export const SWALLOW_MS = 600;
/** The box of a card flying to or from a pile, in CSS pixels, at the pile's centre. */
const PILE_CARD = { width: 34, height: 48 };

let motion: HandMotion | null = null;

/** Start the hand's motion on the battle screen's root element, calling the screen's OnCardDropped. */
export function attach(root: HTMLElement, screen: DotNetRef) {
  detach();
  motion = new HandMotion(root, screen);
}

/** Stop it and remove its copies. */
export function detach() {
  motion?.dispose();
  motion = null;
}

const motionQuery = matchMedia('(prefers-reduced-motion: reduce)');
export const reducedMotion = () => motionQuery.matches;

const centre = (rect: Box) => ({ x: rect.left + rect.width / 2, y: rect.top + rect.height / 2 });

/** A box of the given size centred on another box. */
const boxAt = (rect: Box, size: Size): Box => {
  const c = centre(rect);
  return {
    left: c.x - size.width / 2,
    top: c.y - size.height / 2,
    width: size.width,
    height: size.height,
  };
};

/** The card of the hand's slot an element is in, or null. */
const slotCard = (el: EventTarget | null): string | null =>
  (el as Element | null)?.closest?.<HTMLElement>('.ll-fan__slot[data-card]')?.dataset.card ?? null;

/** Whether the hand shows this card's slot as one the hero can play now. */
const isPlayable = (slot: HTMLElement) => slot.classList.contains('ll-fan__slot--playable');

/**
 * A card's own box, upright, centred where it shows: the box a turned and leaned card in the fan has before its turn,
 * which is the box a flying copy of it is laid out in.
 */
const cardBox = (card: HTMLElement) =>
  boxAt(card.getBoundingClientRect(), { width: card.offsetWidth, height: card.offsetHeight });

/** A copy of a card or other item for a drag or a flight, without the test ids, which belong to the item itself. */
export function copyOf(card: Element): Element {
  const copy = card.cloneNode(true) as Element;
  copy.removeAttribute('data-testid');
  for (const marked of copy.querySelectorAll('[data-testid]'))
    marked.removeAttribute('data-testid');
  copy.classList.remove('ll-card--clickable');
  return copy;
}

/** A press on a card that has not moved far enough to be a drag. */
interface Press {
  pointerId: number;
  slot: HTMLElement;
  card: HTMLElement;
  x: number;
  y: number;
}

/** A card dragged: the copy that follows the pointer, and how it moves. */
interface Drag {
  pointerId: number;
  root: DOMRect;
  slot: HTMLElement;
  card: HTMLElement;
  ghost: HTMLElement;
  inner: HTMLElement;
  grab: { x: number; y: number };
  scale: number;
  handTop: number;
  last: { x: number; y: number; t: number };
  velocity: { x: number; y: number };
  settle: number | ReturnType<typeof setTimeout>;
}

/** A dropped card waiting for its play to show. */
interface Dropped {
  card: string | undefined;
  drag: Drag;
  timer?: ReturnType<typeof setTimeout>;
}

/** The hand's pile counts, for the hero whose seat they are. */
interface Piles {
  seat: string | undefined;
  draw: number | null;
  discard: number | null;
  exhausted: number | null;
}

interface Flight {
  spin?: number;
  arc?: number;
  duration?: number;
  delay?: number;
  className?: string;
  onDone?: () => void;
}

class HandMotion {
  declare root: HTMLElement;
  declare screen: DotNetRef;
  /** A press on a card that has not moved far enough to be a drag. */
  press: Press | null = null;
  drag: Drag | null = null;
  /** The last card pressed, and its box then, to fly it into play from there. */
  pressed: { card: string | undefined; rect: Box; at: number } | null = null;
  /** A dropped card waiting for its play to show. */
  dropped: Dropped | null = null;
  /** The card in play, and its box once it is in place. */
  inPlay: { el: HTMLElement; rect: DOMRect | null | undefined } | null = null;
  hovered: HTMLElement | null = null;
  /** The card a mouse rests on, as last told to the screen, or null. */
  raised: string | null | undefined = null;
  swallowClick = false;
  declare swallowTimer: ReturnType<typeof setTimeout> | undefined;
  declare piles: Piles | null;
  /** The hand's easing, the same as the fan's own motions in app.css. */
  declare ease: string;
  declare listening: AbortController;
  declare observer: MutationObserver;

  constructor(root: HTMLElement, screen: DotNetRef) {
    this.root = root;
    this.screen = screen;
    this.piles = this.readPiles();
    this.ease = getComputedStyle(root).getPropertyValue('--ease-out-soft').trim() || 'ease-out';

    this.listening = new AbortController();
    const on = <E extends Event>(type: string, handler: (ev: E) => void, capture = false) =>
      root.addEventListener(type, handler.bind(this) as EventListener, {
        signal: this.listening.signal,
        capture,
      });
    /* oxlint-disable typescript/unbound-method -- on() binds each handler to this. */
    on('pointerdown', this.onPointerDown);
    on('pointermove', this.onPointerMove);
    on('pointerup', this.onPointerEnd);
    on('pointercancel', this.onPointerEnd);
    on('pointerout', this.onPointerOut);
    on('pointerover', this.onPointerOver);
    on('lostpointercapture', this.onLostCapture);
    // Before the click reaches the card or the board under it.
    on('click', this.onClickCapture, true);
    /* oxlint-enable typescript/unbound-method */

    this.observer = new MutationObserver((records) => this.onMutations(records));
    this.observer.observe(root, {
      childList: true,
      subtree: true,
      characterData: true,
      attributes: true,
      attributeFilter: ['class'],
      attributeOldValue: true,
    });
    const shown = root.querySelector<HTMLElement>('.ll-inplay');
    if (shown)
      this.inPlay = { el: shown, rect: shown.querySelector('.ll-card')?.getBoundingClientRect() };
  }

  dispose() {
    this.observer.disconnect();
    this.listening.abort();
    clearTimeout(this.dropped?.timer);
    clearTimeout(this.swallowTimer);
    for (const own of this.root.querySelectorAll('.ll-drag-ghost, .ll-flight')) own.remove();
  }

  // --- Pointer ------------------------------------------------------------------------------------------------------

  onPointerDown(ev: PointerEvent) {
    // A new press is no longer the drag's: its click is its own.
    this.swallowClick = false;
    if (this.drag || (ev.pointerType === 'mouse' && ev.button !== 0)) return;
    const slot = (ev.target as Element).closest?.<HTMLElement>('.ll-fan__slot[data-card]');
    const card = slot?.querySelector<HTMLElement>('.ll-card');
    // A card is only ever inside a slot.
    if (!slot || !card) return;
    this.press = { pointerId: ev.pointerId, slot, card, x: ev.clientX, y: ev.clientY };
    this.pressed = { card: slot.dataset.card, rect: cardBox(card), at: performance.now() };
  }

  onPointerMove(ev: PointerEvent) {
    if (this.drag) {
      if (ev.pointerId !== this.drag.pointerId) return;
      // A mouse let go where the page did not see it, as in another window, ends the drag there.
      if (ev.pointerType === 'mouse' && ev.buttons === 0) this.endDrag(ev, true);
      else this.moveDrag(ev);
      return;
    }
    const press = this.press;
    if (press && ev.pointerId === press.pointerId) {
      if (isDrag(ev.clientX - press.x, ev.clientY - press.y) && press.slot.isConnected)
        this.startDrag(ev);
      return;
    }
    if (ev.pointerType === 'mouse' && !reducedMotion()) this.hover(ev);
  }

  onPointerEnd(ev: PointerEvent) {
    if (this.drag && ev.pointerId === this.drag.pointerId)
      this.endDrag(ev, ev.type === 'pointercancel');
    if (this.press?.pointerId === ev.pointerId) this.press = null;
  }

  /** The drag's capture taken away, as by the browser. A card losing the capture a touch gave it, to the root, is not. */
  onLostCapture(ev: PointerEvent) {
    if (this.drag && ev.target === this.root && ev.pointerId === this.drag.pointerId)
      this.endDrag(ev, true);
  }

  onPointerOut(ev: PointerEvent) {
    if (this.hovered && !this.hovered.contains(ev.relatedTarget as Node | null)) this.unhover();
    if (ev.pointerType === 'mouse' && !this.drag) this.raise(slotCard(ev.relatedTarget));
  }

  onPointerOver(ev: PointerEvent) {
    if (ev.pointerType === 'mouse' && !this.drag) this.raise(slotCard(ev.target));
  }

  /** Tell the screen the card a mouse rests on or the card dragged, or null for none, when that changes. */
  raise(card: string | null | undefined) {
    if (card === this.raised) return;
    this.raised = card;
    this.screen.invokeMethodAsync('OnCardRaised', card).catch(() => {});
  }

  /**
   * The click that ends a drag is not a click on the card, which would play it, or on the board under it. A mouse click
   * on a card that cannot be played shakes it, so the click is seen to be refused; a touch raises such a card to read.
   */
  onClickCapture(ev: MouseEvent) {
    if (this.swallowClick) {
      this.swallowClick = false;
      ev.stopPropagation();
      ev.preventDefault();
      return;
    }
    const slot = (ev.target as Element).closest?.<HTMLElement>('.ll-fan__slot');
    if (
      !slot ||
      isPlayable(slot) ||
      document.documentElement.dataset.input === 'touch' ||
      reducedMotion()
    )
      return;
    slot
      .querySelector('.ll-card')
      ?.animate(
        [
          { transform: 'none' },
          { transform: 'translateX(-6px) rotate(-2deg)' },
          { transform: 'translateX(5px) rotate(1.5deg)' },
          { transform: 'translateX(-3px)' },
          { transform: 'none' },
        ],
        { duration: 300, easing: 'ease-out' },
      );
  }

  // --- Hover: the raised card turns toward the pointer --------------------------------------------------------------

  hover(ev: PointerEvent) {
    const slot = (ev.target as Element).closest?.<HTMLElement>('.ll-fan__slot');
    if (slot !== this.hovered) this.unhover();
    const card = slot?.querySelector('.ll-card');
    if (!slot || !card || document.documentElement.dataset.input === 'touch') return;
    this.hovered = slot;
    const t = hoverTilt(ev.clientX, ev.clientY, card.getBoundingClientRect());
    const lift = slot.querySelector<HTMLElement>('.ll-fan__lift')!;
    lift.style.setProperty('--tilt-x', `${t.tiltX.toFixed(1)}deg`);
    lift.style.setProperty('--tilt-y', `${t.tiltY.toFixed(1)}deg`);
    lift.style.setProperty('--glare-x', `${t.glareX.toFixed(0)}%`);
    lift.style.setProperty('--glare-y', `${t.glareY.toFixed(0)}%`);
  }

  unhover() {
    const lift = this.hovered?.querySelector<HTMLElement>('.ll-fan__lift');
    for (const name of ['--tilt-x', '--tilt-y', '--glare-x', '--glare-y'])
      lift?.style.removeProperty(name);
    this.hovered = null;
  }

  // --- Drag ---------------------------------------------------------------------------------------------------------

  startDrag(ev: PointerEvent) {
    const { slot, card } = this.press!;
    this.press = null;
    this.unhover();
    this.raise(slot.dataset.card);
    const rect = card.getBoundingClientRect();
    const width = card.offsetWidth;
    const height = card.offsetHeight;
    // The point of the card under the pointer stays under it, and the card scales and leans around that point.
    const grab = {
      x: Math.min(1, Math.max(0, (ev.clientX - rect.left) / rect.width)),
      y: Math.min(1, Math.max(0, (ev.clientY - rect.top) / rect.height)),
    };
    const ghost = document.createElement('div');
    ghost.className = 'll-drag-ghost';
    ghost.setAttribute('aria-hidden', 'true');
    const inner = document.createElement('div');
    inner.className = 'll-drag-ghost__inner';
    inner.style.transformOrigin = `${grab.x * 100}% ${grab.y * 100}%`;
    inner.append(copyOf(card));
    ghost.append(inner);
    this.root.append(ghost);

    slot.dataset.dragging = '';
    this.root.setPointerCapture(ev.pointerId);
    this.drag = {
      pointerId: ev.pointerId,
      root: this.root.getBoundingClientRect(),
      slot,
      card,
      ghost,
      inner,
      grab: { x: grab.x * width, y: grab.y * height },
      scale: rect.width / width,
      handTop: slot.closest('.ll-fan__arc')?.getBoundingClientRect().top ?? innerHeight,
      last: { x: ev.clientX, y: ev.clientY, t: ev.timeStamp },
      velocity: { x: 0, y: 0 },
      settle: 0,
    };
    this.place(ev.clientX, ev.clientY);
    this.lean(UPRIGHT);
    // Shrink to a little over the fan's size once the copy is drawn at the size it was lifted from.
    requestAnimationFrame(() => {
      if (this.drag?.ghost === ghost) {
        this.drag.scale = 1.08;
        this.lean(UPRIGHT);
      }
    });
  }

  moveDrag(ev: PointerEvent) {
    const drag = this.drag!;
    const dt = Math.max(ev.timeStamp - drag.last.t, 1);
    drag.velocity.x = drag.velocity.x * 0.5 + ((ev.clientX - drag.last.x) / dt) * 0.5;
    drag.velocity.y = drag.velocity.y * 0.5 + ((ev.clientY - drag.last.y) / dt) * 0.5;
    drag.last = { x: ev.clientX, y: ev.clientY, t: ev.timeStamp };
    this.place(ev.clientX, ev.clientY);
    this.lean(reducedMotion() ? UPRIGHT : dragTilt(drag.velocity.x, drag.velocity.y));
    // A pointer that stops lets the card straighten.
    clearTimeout(drag.settle);
    drag.settle = setTimeout(() => {
      if (this.drag === drag) {
        drag.velocity = { x: 0, y: 0 };
        this.lean(UPRIGHT);
      }
    }, 90);
    const above = isPlayDrop(ev.clientY, drag.handTop);
    const playable = isPlayable(drag.slot);
    drag.ghost.classList.toggle('ll-drag-ghost--armed', above && playable);
    drag.ghost.classList.toggle('ll-drag-ghost--blocked', above && !playable);
  }

  /** Put the copy's grabbed point under the pointer. */
  place(x: number, y: number) {
    const drag = this.drag!;
    drag.ghost.style.transform = `translate(${x - drag.root.left - drag.grab.x}px, ${y - drag.root.top - drag.grab.y}px)`;
  }

  lean({ sway, tiltX, tiltY }: Tilt) {
    const drag = this.drag!;
    drag.inner.style.transform =
      `perspective(800px) rotate(${sway.toFixed(1)}deg) rotateX(${tiltX.toFixed(1)}deg) ` +
      `rotateY(${tiltY.toFixed(1)}deg) scale(${drag.scale})`;
  }

  endDrag(ev: PointerEvent, cancelled: boolean) {
    const drag = this.drag!;
    this.drag = null;
    this.raise(null);
    clearTimeout(drag.settle);
    if (this.root.hasPointerCapture?.(drag.pointerId))
      this.root.releasePointerCapture(drag.pointerId);
    // The click that follows this release is the drag's, until the next press.
    this.swallowClick = true;
    clearTimeout(this.swallowTimer);
    this.swallowTimer = setTimeout(() => (this.swallowClick = false), SWALLOW_MS);

    if (!cancelled && isPlayable(drag.slot) && isPlayDrop(ev.clientY, drag.handTop)) {
      this.settleDrop();
      const card = drag.slot.dataset.card;
      const dropped: Dropped = { card, drag };
      this.dropped = dropped;
      drag.ghost.classList.remove('ll-drag-ghost--armed');
      const giveUp = () => {
        if (this.dropped === dropped) this.settleDrop();
      };
      this.screen.invokeMethodAsync<boolean>('OnCardDropped', card).then((sent) => {
        if (!sent) giveUp();
        else if (this.dropped === dropped) dropped.timer = setTimeout(giveUp, DROP_WAIT_MS);
      }, giveUp);
      return;
    }
    this.returnToHand(drag);
  }

  /** The dropped card waiting for its play, if one is, goes back to the hand. */
  settleDrop() {
    const dropped = this.dropped;
    if (!dropped) return;
    this.dropped = null;
    clearTimeout(dropped.timer);
    this.returnToHand(dropped.drag);
  }

  /** The dragged card flies back to its place in the fan. */
  returnToHand(drag: Drag) {
    const from = drag.inner.firstElementChild!.getBoundingClientRect();
    drag.ghost.remove();
    // Unless the card was picked up again while it flew back.
    const show = () => {
      if (this.drag?.slot !== drag.slot && this.dropped?.drag.slot !== drag.slot)
        delete drag.slot.dataset.dragging;
    };
    if (!drag.slot.isConnected || reducedMotion()) {
      show();
      return;
    }
    this.fly(drag.card, from, cardBox(drag.card), { arc: 0, duration: 260, onDone: show });
  }

  // --- What happened, read from the page -----------------------------------------------------------------------------

  readPiles(): Piles | null {
    const count = (id: string) => {
      const shown = this.root.querySelector(`[data-testid="${id}"] b`);
      return shown ? Number(shown.textContent) : null;
    };
    const seat = this.root.querySelector<HTMLElement>('[data-testid="draw-pile"]')?.dataset.seat;
    const piles: Piles = {
      seat,
      draw: count('draw-pile'),
      discard: count('discard-pile'),
      exhausted: count('exhausted-pile'),
    };
    return piles.draw === null ? null : piles;
  }

  onMutations(records: MutationRecord[]) {
    const drawn: HTMLElement[] = [];
    let inPlay: HTMLElement | null = null;
    for (const record of records) {
      if (record.type === 'attributes') {
        const el = record.target as HTMLElement;
        if (
          el.classList.contains('ll-fan__motion--drawn') &&
          !record.oldValue?.includes('ll-fan__motion--drawn')
        ) {
          drawn.push(el);
        }
        continue;
      }
      for (const node of record.addedNodes) {
        if (!(node instanceof Element)) continue;
        if (node.matches('.ll-inplay')) inPlay = node as HTMLElement;
        else inPlay = node.querySelector<HTMLElement>('.ll-inplay') ?? inPlay;
        if (node.matches('.ll-fan__motion--drawn')) drawn.push(node as HTMLElement);
        drawn.push(...node.querySelectorAll<HTMLElement>('.ll-fan__motion--drawn'));
      }
    }

    // A hero switch shows another hero's piles: the counts start over, and nothing flies.
    const piles = this.readPiles();
    const before = this.piles;
    this.piles = piles;
    const change =
      piles && before?.seat === piles.seat
        ? pileChange(before as PileCounts, piles as PileCounts)
        : { spent: null, reshuffled: false, reshuffledCount: 0 };

    const left = this.inPlay;
    if (left && !left.el.isConnected) {
      this.inPlay = null;
      if (change.spent && left.rect) this.toPile(left.el, left.rect, change.spent);
    }
    if (inPlay && inPlay !== left?.el) this.intoPlay(inPlay);
    if (change.reshuffled) this.reshuffle(change.reshuffledCount);
    this.drawIn(drawn, change.reshuffled ? 380 : 0);
  }

  // --- Flights -------------------------------------------------------------------------------------------------------

  /**
   * Fly a copy of a card from one box on the screen to another, over everything on the battle screen, and call onDone
   * when it lands. The copy is laid out at the end box's width, so the card's own sizes, which follow its width, are
   * those it lands with.
   */
  fly(
    card: Element,
    from: Box,
    to: Box,
    { spin = 0, arc = 70, duration = 420, delay = 0, className = '', onDone }: Flight = {},
  ) {
    const root = this.root.getBoundingClientRect();
    const flight = document.createElement('div');
    flight.className = `ll-flight ${className}`;
    flight.setAttribute('aria-hidden', 'true');
    flight.style.left = `${to.left - root.left}px`;
    flight.style.top = `${to.top - root.top}px`;
    flight.style.setProperty('--card-w', `${to.width}px`);
    flight.append(
      card instanceof Element && card.classList.contains('ll-card') ? copyOf(card) : card,
    );
    this.root.append(flight);
    const animation = flight.animate(flightKeyframes(from, to, { spin, arc }), {
      duration,
      delay,
      easing: this.ease,
      fill: 'both',
    });
    const land = () => {
      flight.remove();
      onDone?.();
    };
    animation.finished.then(land, land);
  }

  /** A card came into play: from the press or drag that played it, if it was this player's, else as it shows itself. */
  intoPlay(el: HTMLElement) {
    const card = el.querySelector('.ll-card');
    const id = el.dataset.card;
    const dropped = this.dropped?.card === id ? this.dropped : null;
    const pressed =
      this.pressed?.card === id && performance.now() - this.pressed!.at < PRESS_FRESH_MS
        ? this.pressed
        : null;
    this.inPlay = { el, rect: null };
    if (dropped) {
      clearTimeout(dropped.timer);
      this.dropped = null;
    }
    const from = dropped
      ? dropped.drag.inner.firstElementChild!.getBoundingClientRect()
      : pressed?.rect;
    dropped?.drag.ghost.remove();
    this.pressed = null;
    if (!card || !from || reducedMotion()) {
      // The card grows into place by itself (app.css, ll-inplay-enter), and its box is known once it has. A card that
      // was already in play when the screen opened does not land.
      setTimeout(() => {
        if (this.inPlay?.el !== el) return;
        this.inPlay.rect = card?.getBoundingClientRect();
        if (!reducedMotion() && !el.classList.contains('ll-inplay--still')) el.dataset.landed = '';
      }, 380);
      return;
    }
    el.dataset.flown = '';
    el.dataset.landing = '';
    const to = card.getBoundingClientRect();
    this.inPlay.rect = to;
    // The card turns a little as it flies, and lands with a slam (app.css, data-landed).
    this.fly(card, from, to, {
      arc: 40,
      spin: -10,
      duration: 380,
      onDone: () => {
        delete el.dataset.landing;
        el.dataset.landed = '';
      },
    });
  }

  /** The card that left play flies to the pile it went to. */
  toPile(el: HTMLElement, rect: Box, pile: string) {
    const target = this.root.querySelector(`[data-testid="${pile}-pile"]`);
    const card = el.querySelector('.ll-card');
    if (!target || !card || reducedMotion()) return;
    const to = boxAt(target.getBoundingClientRect(), PILE_CARD);
    this.fly(card, rect, to, {
      spin: pile === 'exhausted' ? -40 : 25,
      arc: 60,
      duration: 480,
      className: `ll-flight--${pile}`,
      onDone: () => this.bump(target),
    });
  }

  /** The discard pile's cards fly as card backs to the draw pile. */
  reshuffle(count: number) {
    const discard = this.root.querySelector('[data-testid="discard-pile"]');
    const draw = this.root.querySelector('[data-testid="draw-pile"]');
    if (!discard || !draw || reducedMotion()) return;
    const from = boxAt(discard.getBoundingClientRect(), PILE_CARD);
    const to = boxAt(draw.getBoundingClientRect(), PILE_CARD);
    const backs = Math.min(Math.max(count, 1), 6);
    for (let i = 0; i < backs; i++) {
      const back = document.createElement('div');
      back.className = 'll-card-back';
      this.fly(back, from, to, {
        spin: 180 + i * 12,
        arc: 120,
        duration: 360,
        delay: i * 45,
        onDone: i === backs - 1 ? () => this.bump(draw) : undefined,
      });
    }
  }

  /** Cards drawn fly in from the draw pile, one after another, turning over and settling into the fan. */
  drawIn(motions: HTMLElement[], after: number) {
    const pile = this.root.querySelector('[data-testid="draw-pile"]');
    const fresh = [...new Set(motions)].filter((el) => el.isConnected && !('flown' in el.dataset));
    if (!pile || fresh.length === 0 || reducedMotion()) return;
    fresh.sort((a, b) =>
      a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1,
    );
    const from = centre(pile.getBoundingClientRect());
    // Every box and turn is read before any card starts to fly, so the page is laid out once.
    const placed = fresh.map((el) => ({
      el,
      rot:
        parseFloat(getComputedStyle(el.closest('.ll-fan__slot')!).getPropertyValue('--fan-rot')) ||
        0,
      at: centre(el.getBoundingClientRect()),
    }));
    placed.forEach(({ el, rot, at }, i) => {
      el.dataset.flown = '';
      const start = toLocal(from.x - at.x, from.y - at.y, rot);
      const mid = toLocal((from.x - at.x) / 2, (from.y - at.y) / 2 - 110, rot);
      const delay = after + i * 110;
      el.animate(
        [
          {
            transform: `translate(${start.x}px, ${start.y}px) rotate(${-rot - 30}deg) perspective(600px) rotateY(-80deg) scale(0.3)`,
            opacity: 0,
          },
          {
            transform: `translate(${mid.x}px, ${mid.y}px) rotate(${-rot - 8}deg) perspective(600px) rotateY(-20deg) scale(0.8)`,
            opacity: 1,
            offset: 0.5,
          },
          { transform: 'none', opacity: 1 },
        ],
        { duration: 560, delay, easing: this.ease, fill: 'backwards' },
      );
      setTimeout(() => this.bump(pile), delay);
    });
  }

  /** A pile takes or gives a card: it jumps a little. */
  bump(pile: Element) {
    if (!pile.isConnected) return;
    pile.animate(
      [{ transform: 'none' }, { transform: 'scale(1.18) rotate(-4deg)' }, { transform: 'none' }],
      {
        duration: 260,
        easing: 'ease-out',
      },
    );
  }
}
