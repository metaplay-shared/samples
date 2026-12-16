// What the player's pointers and keys ask of the board (scene.ts), decided without the camera or the page: hover and
// click on hexes, a held touch, a drag, a two-finger pinch and twist, the wheel, and the keys that drive the camera.
//
// Dragging pans the board, so a drag never counts as a click. On a touch screen a tap is the click, and a press held in
// place asks about the hex instead (hold): its release is no click. Two fingers zoom by their spread and turn the board
// by their twist. The orbit controls pan and turn the camera with a press themselves; the board's handlers move it for
// the pinch, the wheel and the keys.
import { MathUtils } from 'three';
import { DRIVE_KEYS, pinchStep, spanOf } from './camera.ts';
import type { Span } from './camera.ts';

/** How long a touch or a pen is held in place, in milliseconds, before it is a hold. */
export const HOLD_MS = 450;
/** How far a press moves, in client pixels across plus down, before it is a drag and no longer a click. */
export const DRAG_PX = 6;
/** How far two fingers twist before the board starts to turn, so a pinch that wobbles only zooms. */
export const TWIST_SLACK = MathUtils.degToRad(10);

/** The parts of a pointer event the input reads. */
export interface PointerLike {
  readonly pointerId: number;
  readonly clientX: number;
  readonly clientY: number;
  readonly pointerType: string;
  readonly button: number;
}

/** The parts of a key event the input reads. A key the camera takes is prevented, so it does nothing else. */
export interface KeyLike {
  readonly key: string;
  readonly code: string;
  readonly ctrlKey: boolean;
  readonly altKey: boolean;
  readonly metaKey: boolean;
  preventDefault(): void;
}

/** What the input asks of the board. Each pointer event the input passes on is the one it was given. */
interface InputHandlers<P> {
  /** A press began. It takes the camera over from a wheel zoom still easing. */
  press(): void;
  /** Hover the hex under `ev`, or with `under` false, no hex. */
  hover(ev: P, under: boolean): void;
  /** A click, or a tap, on the hex under `ev`, the release. */
  click(ev: P): void;
  /** A touch or a pen was held in place on the hex under `ev`, the press. */
  hold(ev: P): void;
  /** A press moved, by any amount: the orbit controls pan or turn the camera with it. */
  moved(): void;
  /** Two fingers moved: multiply the camera's distance by `zoom`, and turn the view by `turn` radians. */
  pinch(zoom: number, turn: number): void;
  /** The wheel turned: multiply the distance the camera is heading for by `zoom`. */
  wheel(zoom: number): void;
}

/** A two-finger pinch: the fingers' span when last measured, and how far they have twisted since it began. */
interface Pinch {
  span: Span;
  twist: number;
}

/** A press of one pointer: where it went down, whether it moved past DRAG_PX, and whether it was held. */
interface Press {
  id: number;
  x: number;
  y: number;
  moved: boolean;
  held: boolean;
}

/**
 * The board's input. The scene passes it the canvas's pointerdown, pointermove and pointerleave (down, move, leave),
 * the page's pointermove, pointerup and pointercancel (drag, up, cancel), the canvas's wheel, and the page's keys and
 * blur. A pointermove over the canvas reaches move before drag. Its methods are bound, so they can be listeners.
 */
export class BoardInput<P extends PointerLike = PointerEvent, K extends KeyLike = KeyboardEvent> {
  /** The keys that drive the camera held now, by `KeyboardEvent.code`. */
  readonly held = new Set<string>();
  private down: Press | null = null;
  private holdTimer: ReturnType<typeof setTimeout> | undefined;
  /** Two fingers: their span when last measured, and how far they have twisted since they went down. */
  private pinching: Pinch | null = null;
  /** The fingers on the canvas, by pointer id. */
  private readonly fingers = new Map<number, { x: number; y: number }>();

  private readonly on: InputHandlers<P>;
  private readonly takesKey: ((ev: K) => boolean) | undefined;

  /** `takesKey` says whether a key that drives the camera is the board's; unset, every one is. */
  constructor(on: InputHandlers<P>, takesKey?: (ev: K) => boolean) {
    this.on = on;
    this.takesKey = takesKey;
  }

  /** A pointer went down on the canvas. A touch or a pen held in place for HOLD_MS is a hold. */
  readonly pointerDown = (ev: P): void => {
    this.on.press();
    clearTimeout(this.holdTimer);
    if (ev.pointerType === 'touch') {
      this.fingers.set(ev.pointerId, { x: ev.clientX, y: ev.clientY });
      if (this.fingers.size > 1) {
        // A second finger makes the press a pinch, which is never a click.
        this.down = null;
        this.pinching = this.startPinch();
        this.on.hover(ev, false);
        return;
      }
    }
    const press: Press = {
      id: ev.pointerId,
      x: ev.clientX,
      y: ev.clientY,
      moved: false,
      held: false,
    };
    this.down = press;
    if (ev.pointerType !== 'mouse')
      this.holdTimer = setTimeout(() => {
        if (this.down !== press || press.moved) return;
        press.held = true;
        this.on.hold(ev);
      }, HOLD_MS);
  };

  /** A pointer moved over the canvas: it hovers the hex under it, unless it drags or pinches. */
  readonly move = (ev: P): void => this.on.hover(ev, !(this.down?.moved || this.pinching));

  /** A pointer moved anywhere on the page: a finger of a pinch, or a press that may become a drag. */
  readonly drag = (ev: P): void => {
    const finger = this.fingers.get(ev.pointerId);
    if (finger) {
      finger.x = ev.clientX;
      finger.y = ev.clientY;
      if (this.pinching) this.pinchMove(this.pinching);
    }
    const down = this.down;
    if (!down || ev.pointerId !== down.id) return;
    // The orbit controls pan or turn the camera with any movement of a press, even one too small to stop it being a
    // click.
    if (ev.clientX !== down.x || ev.clientY !== down.y) this.on.moved();
    if (!down.moved && Math.abs(ev.clientX - down.x) + Math.abs(ev.clientY - down.y) > DRAG_PX) {
      down.moved = true;
      clearTimeout(this.holdTimer);
    }
  };

  /** A pointer was lifted: a press that neither moved nor was held, of the main button, is a click. */
  readonly up = (ev: P): void => this.lift(ev, true);

  /** The browser took a pointer away, which is never a click. */
  readonly cancel = (ev: P): void => this.lift(ev, false);

  /** The pointer left the canvas. */
  readonly leave = (ev: P): void => this.on.hover(ev, false);

  /**
   * The wheel zooms. Each notch moves the distance the camera is heading for, and the board eases the camera there, so
   * the view glides instead of jumping a step per notch.
   */
  readonly wheel = (ev: { readonly deltaY: number; readonly deltaMode: number }): void => {
    // A wheel reports pixels, lines or pages, by device.
    const pixels = ev.deltaY * (ev.deltaMode === 1 ? 32 : ev.deltaMode === 2 ? 320 : 1);
    this.on.wheel(Math.exp(pixels * 0.0012));
  };

  /**
   * The keyboard drives the camera while its keys are held (camera.ts, keyVelocity). Keys pressed with a modifier are
   * left to the page, and so is any key takesKey turns down, such as one typed into a form field.
   */
  readonly keyDown = (ev: K): void => {
    if (ev.key === 'Meta') this.blur();
    if (!DRIVE_KEYS.has(ev.code) || ev.ctrlKey || ev.altKey || ev.metaKey) return;
    if (this.takesKey && !this.takesKey(ev)) return;
    // A key the camera takes does nothing else, such as an arrow scrolling a panel beside the board.
    ev.preventDefault();
    this.held.add(ev.code);
  };

  readonly keyUp = (ev: K): void => void this.held.delete(ev.code);

  /**
   * A key released while the page is in the background, or on a Mac while Cmd is down, never reports its release:
   * losing the focus and pressing Meta let go of every key.
   */
  readonly blur = (): void => this.held.clear();

  /** Stops a hold waiting to fire. */
  dispose(): void {
    clearTimeout(this.holdTimer);
  }

  private lift(ev: P, release: boolean) {
    if (this.fingers.delete(ev.pointerId)) this.pinching = this.startPinch();
    const down = this.down;
    if (!down || ev.pointerId !== down.id) return;
    clearTimeout(this.holdTimer);
    this.down = null;
    if (release && !down.moved && !down.held && ev.button === 0) this.on.click(ev);
  }

  // Two fingers on the canvas are a pinch, measured from where they are now. Any other count is none.
  private startPinch(): Pinch | null {
    if (this.fingers.size !== 2) return null;
    const [a, b] = this.fingers.values();
    return { span: spanOf(a!, b!), twist: 0 };
  }

  private pinchMove(pinch: Pinch) {
    const [a, b] = this.fingers.values();
    const span = spanOf(a!, b!);
    const step = pinchStep(pinch.span, span);
    pinch.span = span;
    // The board turns once the fingers have twisted past the slack, and from there follows them.
    const turning = Math.abs(pinch.twist) > TWIST_SLACK;
    pinch.twist += step.twist;
    this.on.pinch(step.zoom, turning ? step.twist : 0);
  }
}
