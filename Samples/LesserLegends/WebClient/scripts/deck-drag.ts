// The deck screen's drag and drop (DeckScreen.razor): what the page does between Blazor's renders, where a round trip
// through .NET per pointer move would be too slow.
//
// - What can be dragged is marked data-drag ("card:<id>" or "deed:<id>") with data-side, where it lies: "deck" or
//   "pool" for a card, "socket" or "tray" for a Deed. What takes a drop is marked data-drop, with the same names, or
//   "tray:deeds" for the Deed tray as a whole. `accepts` decides which drops a drag may make.
// - A press that moves far enough lifts a copy of the item, which follows the pointer and leans with its speed. While
//   it is lifted the root carries data-dragging (the kind and side), so the stylesheet marks every place it may go, and
//   the place under the pointer carries data-over. Let go over such a place, the screen is told (OnDrop). Anywhere
//   else, the copy flies back.
// - A finger in a tray that scrolls must hold still for a moment first, so a swipe still scrolls the tray.
// - Whatever the screen changes, by a drop or a button, the marked items (data-flip) glide from where they were to
//   where the next render puts them, so a swap shows the two cards trading places.
// - A drag is never also a click.
//
// With reduced motion the copy still follows the pointer, but nothing glides.

import type { DotNetRef } from './dotnet.d.ts';
import { dragTilt, flightKeyframes, isDrag } from './hand-motion-math.js';
import { SWALLOW_MS, copyOf, reducedMotion } from './hand-motion.js';

/** How long a finger must rest on an item in a scrolling tray before it lifts, in milliseconds. */
const HOLD_MS = 220;
/** How long the items glide to their new places, in milliseconds. */
const GLIDE_MS = 280;

/** A thing that can be dragged or take a drop: its kind and id, as the markup names it, with the side it lies on. */
export interface Mark {
  kind: string;
  id: string;
  side?: string;
}

const parse = (value: string | undefined): Mark | null => {
  if (!value) return null;
  const at = value.indexOf(':');
  return at < 0 ? null : { kind: value.slice(0, at), id: value.slice(at + 1) };
};

/**
 * Whether an item of a kind lifted from a side may be let go on another place than its own. A card trades places with
 * another card, but two cards of the pool have nothing to trade. A Deed goes into a socket, and one from a socket may
 * also go back to the tray.
 */
export function accepts(drag: Mark, side: string, drop: Mark): boolean {
  if (drag.kind === 'card')
    return drop.kind === 'card' && !(side === 'pool' && drop.side === 'pool');
  if (drag.kind === 'deed')
    return drop.kind === 'socket' || (drop.kind === 'tray' && side === 'socket');
  return false;
}

/** A press on an item that has not yet become a drag. */
interface Press {
  pointerId: number;
  item: HTMLElement;
  x: number;
  y: number;
  /** For a finger in a scrolling tray: the timer that lifts the item. */
  hold: ReturnType<typeof setTimeout> | undefined;
  touchInTray: boolean;
}

interface Drag {
  pointerId: number;
  item: HTMLElement;
  mark: Mark;
  side: string;
  ghost: HTMLElement;
  inner: HTMLElement;
  /** The point of the item under the pointer, from the item's top-left corner, in CSS pixels. */
  grab: { x: number; y: number };
  last: { x: number; y: number; t: number };
  velocity: { x: number; y: number };
  over: HTMLElement | null;
  settle: ReturnType<typeof setTimeout> | undefined;
}

let active: DeckDrag | null = null;

/** Start the drag and drop on the deck screen's root element, calling the screen's OnDrop. */
export function attach(root: HTMLElement, screen: DotNetRef) {
  detach();
  active = new DeckDrag(root, screen);
}

/** Stop it and remove its copy. */
export function detach() {
  active?.dispose();
  active = null;
}

/**
 * Remember where every marked item is now, so that after the next render each glides from there to its new place.
 * The screen calls it before a change that a button makes.
 */
export function snapshot() {
  active?.snapshot();
}

/** The window is too narrow to keep the inspector beside the loadout, so it opens over the screen (app.css). */
const narrowQuery = matchMedia('(max-width: 1199px)');

/** Whether the inspector opens over the screen when a card is picked. */
export function inspectorOverlays(): boolean {
  return narrowQuery.matches;
}

/** Glide the items remembered by the last snapshot to where the render put them. */
export function glide() {
  active?.glide();
}

class DeckDrag {
  root: HTMLElement;
  screen: DotNetRef;
  press: Press | null = null;
  drag: Drag | null = null;
  swallowClick = false;
  swallowTimer: ReturnType<typeof setTimeout> | undefined;
  /** Where each marked item was at the last snapshot, by its data-flip key. */
  before = new Map<string, DOMRect>();
  off: Array<() => void> = [];

  constructor(root: HTMLElement, screen: DotNetRef) {
    this.root = root;
    this.screen = screen;
    const on = <K extends keyof HTMLElementEventMap>(
      type: K,
      handler: (ev: HTMLElementEventMap[K]) => void,
      options?: AddEventListenerOptions | boolean,
    ) => {
      const bound = handler.bind(this) as EventListener;
      root.addEventListener(type, bound, options);
      this.off.push(() => root.removeEventListener(type, bound, options));
    };
    /* oxlint-disable typescript/unbound-method -- `on` binds each handler to this object. */
    on('pointerdown', this.onPointerDown);
    on('pointermove', this.onPointerMove);
    on('pointerup', this.onPointerEnd);
    on('pointercancel', this.onPointerEnd);
    on('lostpointercapture', this.onLostCapture);
    on('click', this.onClickCapture, true);
    // A held finger that has lifted an item keeps the tray from scrolling under it. Only a listener that is not
    // passive may stop the scroll, and touch-action cannot change once a touch has begun.
    on('touchmove', this.onTouchMove, { passive: false });
    on('contextmenu', this.onContextMenu);
    /* oxlint-enable typescript/unbound-method */
  }

  dispose() {
    for (const off of this.off) off();
    this.off = [];
    if (this.press) clearTimeout(this.press.hold);
    if (this.drag) {
      this.drag.ghost.remove();
      delete this.root.dataset.dragging;
      delete this.drag.item.dataset.lifted;
    }
    this.drag = null;
    this.press = null;
    clearTimeout(this.swallowTimer);
  }

  onPointerDown(ev: PointerEvent) {
    this.swallowClick = false;
    if (this.drag || this.press || (ev.pointerType === 'mouse' && ev.button !== 0)) return;
    const item = (ev.target as Element).closest?.<HTMLElement>('[data-drag]');
    // A control inside an item that is marked data-nodrag, such as a socket's take-off button, is pressed, not dragged.
    if (!item || (ev.target as Element).closest('[data-nodrag]')) return;
    const touchInTray = ev.pointerType !== 'mouse' && !!item.closest('[data-scrolls]');
    const press: Press = {
      pointerId: ev.pointerId,
      item,
      x: ev.clientX,
      y: ev.clientY,
      hold: undefined,
      touchInTray,
    };
    if (touchInTray)
      press.hold = setTimeout(() => {
        if (this.press !== press) return;
        this.startDrag(press, press.x, press.y);
      }, HOLD_MS);
    this.press = press;
  }

  onPointerMove(ev: PointerEvent) {
    if (this.drag && ev.pointerId === this.drag.pointerId) {
      this.moveDrag(ev);
      return;
    }
    const press = this.press;
    if (
      !press ||
      ev.pointerId !== press.pointerId ||
      !isDrag(ev.clientX - press.x, ev.clientY - press.y)
    )
      return;
    // A finger that moves before its hold is up is scrolling the tray.
    if (press.touchInTray) {
      clearTimeout(press.hold);
      this.press = null;
      return;
    }
    this.startDrag(press, ev.clientX, ev.clientY);
    this.moveDrag(ev);
  }

  onPointerEnd(ev: PointerEvent) {
    if (this.drag && ev.pointerId === this.drag.pointerId)
      this.endDrag(ev.type === 'pointercancel');
    if (this.press?.pointerId === ev.pointerId) {
      clearTimeout(this.press.hold);
      this.press = null;
    }
  }

  onLostCapture(ev: PointerEvent) {
    if (this.drag && ev.pointerId === this.drag.pointerId) this.endDrag(true);
  }

  onTouchMove(ev: TouchEvent) {
    if (this.drag) ev.preventDefault();
  }

  onContextMenu(ev: Event) {
    // A held finger would open the browser's menu on the item it lifts.
    if (this.drag) ev.preventDefault();
  }

  onClickCapture(ev: MouseEvent) {
    if (!this.swallowClick) return;
    this.swallowClick = false;
    ev.stopPropagation();
    ev.preventDefault();
  }

  startDrag(press: Press, x: number, y: number) {
    const mark = parse(press.item.dataset.drag);
    this.press = null;
    if (!mark) return;
    const rect = press.item.getBoundingClientRect();
    const ghost = document.createElement('div');
    ghost.className = 'll-drag-ghost ll-drag-ghost--deck';
    ghost.setAttribute('aria-hidden', 'true');
    const inner = document.createElement('div');
    inner.className = 'll-drag-ghost__inner';
    const grab = { x: x - rect.left, y: y - rect.top };
    inner.style.transformOrigin = `${grab.x}px ${grab.y}px`;
    inner.style.width = `${rect.width}px`;
    inner.style.setProperty('--card-w', `${rect.width}px`);
    inner.append(copyOf(press.item));
    ghost.append(inner);
    document.body.append(ghost);

    const side = press.item.dataset.side ?? '';
    press.item.dataset.lifted = '';
    this.root.dataset.dragging = `${mark.kind}-${side}`;
    this.root.setPointerCapture(press.pointerId);
    this.drag = {
      pointerId: press.pointerId,
      item: press.item,
      mark,
      side,
      ghost,
      inner,
      grab,
      last: { x, y, t: performance.now() },
      velocity: { x: 0, y: 0 },
      over: null,
      settle: undefined,
    };
    this.place(x, y);
    this.lean(0, 0, 0, 1);
    requestAnimationFrame(() => {
      if (this.drag?.ghost === ghost) this.lean(0, 0, 0, 1.06);
    });
  }

  moveDrag(ev: PointerEvent) {
    const drag = this.drag!;
    const now = performance.now();
    const dt = Math.max(now - drag.last.t, 1);
    drag.velocity.x = drag.velocity.x * 0.5 + ((ev.clientX - drag.last.x) / dt) * 0.5;
    drag.velocity.y = drag.velocity.y * 0.5 + ((ev.clientY - drag.last.y) / dt) * 0.5;
    drag.last = { x: ev.clientX, y: ev.clientY, t: now };
    this.place(ev.clientX, ev.clientY);
    const tilt = reducedMotion()
      ? { sway: 0, tiltX: 0, tiltY: 0 }
      : dragTilt(drag.velocity.x, drag.velocity.y);
    this.lean(tilt.sway, tilt.tiltX, tilt.tiltY, 1.06);
    clearTimeout(drag.settle);
    drag.settle = setTimeout(() => {
      if (this.drag === drag) this.lean(0, 0, 0, 1.06);
    }, 90);
    this.setOver(this.targetAt(ev.clientX, ev.clientY));
  }

  endDrag(cancelled: boolean) {
    const drag = this.drag!;
    // The place lit under the copy is where it lands.
    const target = cancelled ? null : drag.over;
    this.setOver(null);
    this.drag = null;
    clearTimeout(drag.settle);
    if (this.root.hasPointerCapture?.(drag.pointerId))
      this.root.releasePointerCapture(drag.pointerId);
    this.swallowClick = true;
    clearTimeout(this.swallowTimer);
    this.swallowTimer = setTimeout(() => (this.swallowClick = false), SWALLOW_MS);
    delete this.root.dataset.dragging;

    if (!target) {
      this.flyBack(drag);
      return;
    }
    // The lifted item starts its glide from the copy, which is where the player let it go.
    this.snapshot();
    this.before.set(`${drag.mark.kind}-${drag.mark.id}`, drag.inner.getBoundingClientRect());
    drag.ghost.remove();
    delete drag.item.dataset.lifted;
    this.screen
      .invokeMethodAsync<boolean>('OnDrop', drag.item.dataset.drag, target.dataset.drop)
      .then(
        () => this.glide(),
        () => this.glide(),
      );
  }

  /** The place under the pointer that takes this drag, or null. */
  targetAt(x: number, y: number): HTMLElement | null {
    const drag = this.drag;
    if (!drag) return null;
    for (const el of document.elementsFromPoint(x, y)) {
      const place = (el as HTMLElement).closest?.<HTMLElement>('[data-drop]');
      if (!place || place === drag.item || !this.root.contains(place)) continue;
      const drop = parse(place.dataset.drop);
      if (!drop) continue;
      drop.side = place.dataset.side;
      if (accepts(drag.mark, drag.side, drop)) return place;
    }
    return null;
  }

  setOver(place: HTMLElement | null) {
    const drag = this.drag!;
    if (drag.over === place) return;
    if (drag.over) delete drag.over.dataset.over;
    if (place) place.dataset.over = '';
    drag.over = place;
    drag.ghost.classList.toggle('ll-drag-ghost--armed', !!place);
  }

  place(x: number, y: number) {
    const drag = this.drag!;
    drag.ghost.style.transform = `translate(${x - drag.grab.x}px, ${y - drag.grab.y}px)`;
  }

  lean(sway: number, tiltX: number, tiltY: number, scale: number) {
    const drag = this.drag;
    if (!drag) return;
    drag.inner.style.transform = `perspective(700px) rotateX(${tiltX}deg) rotateY(${tiltY}deg) rotate(${sway}deg) scale(${scale})`;
  }

  /** The copy flies back to the item it was lifted from, and the item shows again when it lands. */
  flyBack(drag: Drag) {
    const done = () => {
      drag.ghost.remove();
      delete drag.item.dataset.lifted;
    };
    if (reducedMotion() || !drag.item.isConnected) {
      done();
      return;
    }
    const from = drag.inner.getBoundingClientRect();
    const to = drag.item.getBoundingClientRect();
    drag.inner.style.transform = '';
    drag.ghost.style.transform = `translate(${to.left}px, ${to.top}px)`;
    const animation = drag.ghost.animate(
      [
        { transform: `translate(${from.left}px, ${from.top}px)` },
        { transform: `translate(${to.left}px, ${to.top}px)` },
      ],
      { duration: GLIDE_MS, easing: 'cubic-bezier(0.2, 0.9, 0.3, 1)' },
    );
    animation.onfinish = done;
    animation.oncancel = done;
  }

  snapshot() {
    this.before.clear();
    for (const el of this.root.querySelectorAll<HTMLElement>('[data-flip]'))
      this.before.set(el.dataset.flip!, el.getBoundingClientRect());
  }

  glide() {
    const before = this.before;
    this.before = new Map();
    if (reducedMotion() || before.size === 0) return;
    for (const el of this.root.querySelectorAll<HTMLElement>('[data-flip]')) {
      const was = before.get(el.dataset.flip!);
      if (!was) continue;
      const now = el.getBoundingClientRect();
      if (
        Math.abs(was.left - now.left) < 1 &&
        Math.abs(was.top - now.top) < 1 &&
        Math.abs(was.width - now.width) < 1
      )
        continue;
      // Only the transform animates, so the glide stays off the main thread. The item rises over its neighbours
      // while it moves.
      el.style.transformOrigin = 'top left';
      el.style.zIndex = '5';
      const animation = el.animate(flightKeyframes(was, now, { arc: 0 }), {
        duration: GLIDE_MS,
        easing: 'cubic-bezier(0.2, 0.9, 0.3, 1)',
      });
      const done = () => {
        el.style.transformOrigin = '';
        el.style.zIndex = '';
      };
      animation.onfinish = done;
      animation.oncancel = done;
    }
  }
}
