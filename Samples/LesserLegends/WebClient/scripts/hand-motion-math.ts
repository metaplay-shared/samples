// The arithmetic of the hand's motion (hand-motion.js), with no page: unit-tested in hand-motion-math.test.ts.

/** A box on the screen, in CSS pixels. */
export interface Box {
  left: number;
  top: number;
  width: number;
  height: number;
}

export interface Size {
  width: number;
  height: number;
}

/** How a card leans, in degrees. */
export interface Tilt {
  sway: number;
  tiltX: number;
  tiltY: number;
}

/** The counts of the hand's piles. */
export interface PileCounts {
  draw: number;
  discard: number;
  exhausted: number;
}

/** How far a press must move, in CSS pixels, before it is a drag rather than a click or a tap. */
export const DRAG_START_PX = 10;

/** How far above the top of the resting hand a dragged card must be let go to be played, in CSS pixels. */
export const PLAY_ABOVE_PX = 40;

const clamp = (value: number, limit: number) => Math.max(-limit, Math.min(limit, value));

/** Whether a press that has moved this far from where it went down has become a drag. */
export function isDrag(dx: number, dy: number) {
  return Math.hypot(dx, dy) >= DRAG_START_PX;
}

/** Whether a card let go at this height plays: above the hand, where it is clearly out of the fan. */
export function isPlayDrop(pointerY: number, handTop: number) {
  return pointerY < handTop - PLAY_ABOVE_PX;
}

/**
 * A move on the screen, in the frame of an element turned by `deg` degrees clockwise: what to translate it by, inside
 * that turn, to move it by (dx, dy) on the screen.
 */
export function toLocal(dx: number, dy: number, deg: number) {
  const rad = (deg * Math.PI) / 180;
  const cos = Math.cos(rad);
  const sin = Math.sin(rad);
  return { x: dx * cos + dy * sin, y: -dx * sin + dy * cos };
}

/**
 * How a dragged card leans with the pointer's velocity, in pixels per millisecond: it swings toward the way it moves,
 * as a card held by one corner does, and its face turns into the motion. All in degrees, and bounded.
 */
export function dragTilt(vx: number, vy: number): Tilt {
  return {
    sway: clamp(vx * 14, 16),
    tiltX: clamp(-vy * 22, 24),
    tiltY: clamp(vx * 22, 24),
  };
}

/**
 * How a raised card turns toward the pointer resting on it: the corner under the pointer dips away, as if pressed,
 * and the glare follows the pointer. The tilts are in degrees, the glare in percent of the card.
 */
export function hoverTilt(x: number, y: number, rect: Box) {
  const nx = rect.width > 0 ? ((x - rect.left) / rect.width) * 2 - 1 : 0;
  const ny = rect.height > 0 ? ((y - rect.top) / rect.height) * 2 - 1 : 0;
  const cx = clamp(nx, 1);
  const cy = clamp(ny, 1);
  return {
    tiltX: -cy * 9,
    tiltY: cx * 11,
    glareX: (cx + 1) * 50,
    glareY: (cy + 1) * 50,
  };
}

/**
 * What became of the hand's piles between two counts, { draw, discard, exhausted }: where the card that left play
 * went, if one did, and whether the discard pile was shuffled back into the draw pile. Only a reshuffle empties the
 * discard pile, and only a card leaving play adds to the discard or exhausted pile.
 */
export function pileChange(before: PileCounts, after: PileCounts) {
  const reshuffled = after.discard < before.discard && after.discard === 0;
  const spent =
    after.exhausted > before.exhausted
      ? 'exhausted'
      : !reshuffled && after.discard > before.discard
        ? 'discard'
        : null;
  return { spent, reshuffled, reshuffledCount: reshuffled ? before.discard : 0 };
}

/**
 * The keyframes of a card flying from one box on the screen to another, as a transform of the card at the end
 * box, whose origin is its top left corner. It rises on the way, in an arc, and turns `spin` degrees on the way in.
 */
export function flightKeyframes(from: Box, to: Box, { spin = 0, arc = 80 } = {}): Keyframe[] {
  const dx = from.left - to.left;
  const dy = from.top - to.top;
  const scale = to.width > 0 ? from.width / to.width : 1;
  const mid = `translate(${dx / 2}px, ${dy / 2 - arc}px) rotate(${spin / 2}deg) scale(${(scale + 1) / 2})`;
  return [
    { transform: `translate(${dx}px, ${dy}px) rotate(${spin}deg) scale(${scale})` },
    { transform: mid, offset: 0.5 },
    { transform: 'none' },
  ];
}
