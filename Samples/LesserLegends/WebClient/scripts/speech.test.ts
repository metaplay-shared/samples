import { describe, expect, test } from 'vite-plus/test';

import * as speech from './speech.ts';

// Where the battle screen's speech balloons stand (speech.ts, layOut), which needs no page.
const area = { left: 0, top: 0, right: 800, bottom: 400 };
const balloon = { w: 90, h: 30 };
/** Where a balloon's tail points: its tip, `reach` under the box. */
const tip = (p: speech.Placed) => ({ x: p.left + p.tail + p.lean, y: p.top + balloon.h + p.reach });
const meet = (a: speech.Placed, b: speech.Placed) =>
  a.left < b.left + balloon.w &&
  b.left < a.left + balloon.w &&
  a.top < b.top + balloon.h &&
  b.top < a.top + balloon.h;
const two = (
  x1: number,
  y1: number,
  x2: number,
  y2: number,
  within = area,
): [speech.Placed, speech.Placed] =>
  speech.layOut(
    [
      { x: x1, y: y1, ...balloon },
      { x: x2, y: y2, ...balloon },
    ],
    within,
  ) as [speech.Placed, speech.Placed];

describe('a speech balloon', () => {
  test('stands centered over its hero, its tail pointing at the hero', () => {
    const p = speech.layOut([{ x: 400, y: 200, ...balloon }], area)[0]!;
    expect(p).toEqual({
      left: 355,
      top: 200 - speech.TAIL_H - balloon.h,
      tail: 45,
      lean: 0,
      reach: speech.TAIL_H,
    });
    expect(tip(p)).toEqual({ x: 400, y: 200 });
  });

  test('stays inside the area, and its tail still points at a hero near the side', () => {
    const p = speech.layOut([{ x: 20, y: 200, ...balloon }], area)[0]!;
    expect(p.left).toBe(area.left);
    expect(tip(p)).toEqual({ x: 20, y: 200 });
  });

  test('pushed down onto its hero by the top of the area, has no tail', () => {
    const p = speech.layOut([{ x: 400, y: 30, ...balloon }], area)[0]!;
    expect(p.top).toBe(area.top);
    expect(p.reach).toBe(0);
    expect(p.lean).toBe(0);
  });

  test('leans its tail toward a hero past the area', () => {
    const p = speech.layOut([{ x: 795, y: 200, ...balloon }], area)[0]!;
    expect(p.left + balloon.w).toBe(area.right);
    expect(p.tail).toBe(balloon.w - speech.TAIL_END);
    expect(tip(p)).toEqual({ x: 795, y: 200 });
  });
});

describe('two heroes speaking at once', () => {
  test('stand side by side when their heroes stand close', () => {
    const [a, b] = two(400, 200, 430, 210);
    expect(meet(a, b)).toBe(false);
    expect(b.left - (a.left + balloon.w)).toBeGreaterThanOrEqual(speech.GAP);
    expect(a.top).toBe(200 - speech.TAIL_H - balloon.h);
  });

  test('stand side by side at the edge of the area, where one cannot move its share', () => {
    const [a, b] = two(760, 200, 790, 200, { ...area, right: 794 });
    expect(meet(a, b)).toBe(false);
    expect(a.top).toBe(b.top);
    expect(b.left + balloon.w).toBe(794);
  });

  test('stand one above the other where the area leaves no room side by side, the upper reaching down to its hero', () => {
    const narrow = { ...area, right: 120 };
    const [a, b] = two(50, 300, 70, 310, narrow);
    expect(meet(a, b)).toBe(false);
    const upper = a.top < b.top ? a : b;
    expect(tip(upper).y).toBe(upper === a ? 300 : 310);
    for (const p of [a, b]) expect(p.left + balloon.w).toBeLessThanOrEqual(narrow.right);
  });

  test('stand one below the other where there is no room above', () => {
    const [a, b] = two(50, 60, 70, 70, { ...area, right: 120 });
    expect(meet(a, b)).toBe(false);
    expect(Math.abs(a.top - b.top)).toBe(balloon.h + speech.GAP);
  });

  test('stay where they are when they do not meet', () => {
    const [a, b] = two(200, 200, 600, 200);
    expect(tip(a)).toEqual({ x: 200, y: 200 });
    expect(tip(b)).toEqual({ x: 600, y: 200 });
  });
});
