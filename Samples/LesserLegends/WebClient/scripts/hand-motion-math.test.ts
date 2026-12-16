import { describe, expect, test } from 'vite-plus/test';

import * as math from './hand-motion-math.ts';

// The arithmetic of the battle screen's hand motion (hand-motion-math.ts), which has no page.

describe('a press on a card', () => {
  test('becomes a drag only once it has moved far enough, in any direction', () => {
    expect(math.isDrag(0, 0)).toBe(false);
    expect(math.isDrag(math.DRAG_START_PX - 1, 0)).toBe(false);
    expect(math.isDrag(0, -math.DRAG_START_PX)).toBe(true);
    expect(math.isDrag(8, 8)).toBe(true);
  });

  test('plays when let go clearly above the hand, and not over it or just above it', () => {
    const handTop = 700;
    expect(math.isPlayDrop(800, handTop)).toBe(false);
    expect(math.isPlayDrop(handTop - math.PLAY_ABOVE_PX + 1, handTop)).toBe(false);
    expect(math.isPlayDrop(handTop - math.PLAY_ABOVE_PX - 1, handTop)).toBe(true);
  });
});

describe('a move on the screen in a turned frame', () => {
  test('is the same move in an upright frame', () => {
    expect(math.toLocal(30, -20, 0)).toEqual({ x: 30, y: -20 });
  });

  test('turns back by the frame turn, so the element moves the right way on the screen', () => {
    // A frame turned a quarter clockwise: its own x axis points down the screen.
    const local = math.toLocal(0, 10, 90);
    expect(local.x).toBeCloseTo(10);
    expect(local.y).toBeCloseTo(0);
  });

  test('keeps the distance', () => {
    const local = math.toLocal(30, 40, 8);
    expect(Math.hypot(local.x, local.y)).toBeCloseTo(50);
  });
});

describe('a dragged card', () => {
  test('stands straight when still', () => {
    const tilt = math.dragTilt(0, 0);
    expect([tilt.sway, tilt.tiltX, tilt.tiltY].map(Math.abs)).toEqual([0, 0, 0]);
  });

  test('swings and turns toward the way it moves', () => {
    const right = math.dragTilt(0.5, 0);
    expect(right.sway).toBeGreaterThan(0);
    expect(right.tiltY).toBeGreaterThan(0);
    const up = math.dragTilt(0, -0.5);
    expect(up.tiltX).toBeGreaterThan(0);
  });

  test('leans no further however fast it moves', () => {
    const fast = math.dragTilt(100, -100);
    const faster = math.dragTilt(1000, -1000);
    expect(faster).toEqual(fast);
  });
});

describe('a raised card under the pointer', () => {
  const rect = { left: 100, top: 200, width: 200, height: 280 };

  test('lies flat with the pointer at its centre, with the glare there too', () => {
    const tilt = math.hoverTilt(200, 340, rect);
    expect(Math.abs(tilt.tiltX)).toBe(0);
    expect(Math.abs(tilt.tiltY)).toBe(0);
    expect([tilt.glareX, tilt.glareY]).toEqual([50, 50]);
  });

  test('turns toward a corner the pointer rests on, and no further past its edge', () => {
    const corner = math.hoverTilt(300, 200, rect);
    expect(corner.tiltY).toBeGreaterThan(0);
    expect(corner.tiltX).toBeGreaterThan(0);
    expect(math.hoverTilt(900, -900, rect)).toEqual(corner);
  });
});

describe('the piles', () => {
  const piles = (draw: number, discard: number, exhausted: number) => ({
    draw,
    discard,
    exhausted,
  });

  test('show a card that left play going to the discard pile', () => {
    expect(math.pileChange(piles(5, 2, 0), piles(5, 3, 0))).toEqual({
      spent: 'discard',
      reshuffled: false,
      reshuffledCount: 0,
    });
  });

  test('show a card that exhausts going to the exhausted pile', () => {
    expect(math.pileChange(piles(5, 2, 0), piles(5, 2, 1)).spent).toBe('exhausted');
  });

  test('show a reshuffle when the discard pile empties, with how many cards went back', () => {
    const change = math.pileChange(piles(0, 4, 1), piles(1, 0, 1));
    expect(change).toEqual({ spent: null, reshuffled: true, reshuffledCount: 4 });
  });

  test('show nothing for a draw', () => {
    expect(math.pileChange(piles(5, 2, 0), piles(3, 2, 0))).toEqual({
      spent: null,
      reshuffled: false,
      reshuffledCount: 0,
    });
  });
});

describe('a flight', () => {
  test('starts on the box it leaves, as a transform of the box it lands on, and ends untransformed', () => {
    const from = { left: 100, top: 500, width: 150, height: 210 };
    const to = { left: 20, top: 300, width: 176, height: 246 };
    const frames = math.flightKeyframes(from, to, { spin: 10 });
    expect(frames[0]!.transform).toBe(`translate(80px, 200px) rotate(10deg) scale(${150 / 176})`);
    expect(frames.at(-1)!.transform).toBe('none');
  });

  test('rises in an arc on the way', () => {
    const from = { left: 0, top: 0, width: 100, height: 140 };
    const to = { left: 200, top: 0, width: 100, height: 140 };
    expect(math.flightKeyframes(from, to, { arc: 80 })[1]!.transform).toContain(
      'translate(-100px, -80px)',
    );
  });
});
